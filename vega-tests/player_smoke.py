"""Run EssentialsPlus against a fresh loopback Vega instance using a disposable copy of a test WLD."""
import argparse
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import struct
import subprocess
from tempfile import TemporaryDirectory
import time
import uuid


# Dirt, stone, silver coins, a copper pickaxe and a stack to ban during the test.
STARTER = [(2, 3), (3, 7), (72, 4), (3509, 1), (8, 5)]


def frame(kind, data=b""):
    return struct.pack("<HB", len(data) + 3, kind) + data


def text(value):
    data = value.encode("utf-8")
    assert len(data) < 128
    return bytes([len(data)]) + data


class Client:
    def __init__(self, sock, password):
        self.sock = sock
        self.slot = self.spawn = None
        self.slots = dict(enumerate(STARTER))
        self.send(1, text("Terraria329"))
        spawned = False
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            kind, data = self.receive()
            if kind == 37:
                self.send(38, text(password))
            elif kind == 3:
                self.slot = slot = data[0]
                info = struct.pack("<BBBfB", slot, 0, 1, 0, 0) + text("EssFixture")
                info += struct.pack("<BHB", 0, 1023, 0) + bytes([96, 88, 112] * 7 + [0] * 3)
                self.send(4, info)
                self.send(68, text(str(uuid.uuid4())))
                self.send(16, struct.pack("<Bhh", slot, 100, 100))
                self.send(42, struct.pack("<Bhh", slot, 20, 20))
                self.send(50, bytes([slot, 0, 0]))
                self.send(147, struct.pack("<BBH", slot, 0, 1023))
                self.send(164, bytes([slot, 0, 0, 0]))
                slots = [*range(139), *range(299, 339), *range(499, 540), *range(700, 740), *range(900, 990)]
                for i in slots:
                    item, count = self.slots.get(i, (0, 0))
                    self.send(5, struct.pack("<BHHBHB", slot, i, count, 0, item, 0))
                self.send(6)
            elif kind == 7 and self.spawn is None:
                self.spawn = struct.unpack_from("<hh", data, 10)
                self.send(8, struct.pack("<iiB", -1, -1, 0))
            elif kind == 49 and not spawned:
                self.send(12, struct.pack("<BhhihhBB", self.slot, *self.spawn, 0, 0, 0, 0, 1))
                spawned = True
            elif kind == 12 and not spawned and data[0] == self.slot:
                self.send(12, data[:1] + b"\xff" * 4 + data[5:])
                spawned = True
            elif kind == 129:
                self.select(0)
                return
        raise TimeoutError("Join did not finish")

    def send(self, kind, data=b""):
        self.sock.sendall(frame(kind, data))

    def select(self, index):
        self.send(13, struct.pack("<6Bff", self.slot, 0, 0, 0, 0, index,
                                  self.spawn[0] * 16 - 2, self.spawn[1] * 16 - 42))

    def read(self, length):
        data = bytearray()
        while len(data) < length:
            part = self.sock.recv(length - len(data))
            if not part:
                raise ConnectionError("Local client disconnected")
            data.extend(part)
        return data

    def receive(self):
        length, kind = struct.unpack("<HB", self.read(3))
        data = self.read(length - 3)
        if kind == 2:
            raise ConnectionError(f"Local client rejected: {data!r}")
        if kind == 5 and data[0] == self.slot:
            _, index, count, prefix, item, flags = struct.unpack("<BhhBhB", data)
            self.slots[index] = (item, count)
        if kind == 165:
            self.send(165, data)
        return kind, data

    def command(self, command, expected):
        time.sleep(.65)
        self.send(82, b"\x01\x00" + text("") + text(command))
        deadline = time.monotonic() + 6
        while time.monotonic() < deadline:
            kind, data = self.receive()
            if kind == 82 and data[:2] == b"\x01\x00":
                start = 4
                length = shift = 0
                while True:
                    part = data[start]
                    start += 1
                    length |= (part & 127) << shift
                    if part < 128:
                        break
                    shift += 7
                line = data[start:start + length].decode("utf-8", "replace")
                if expected.casefold() in line.casefold():
                    print(command.split()[0], line, flush=True)
                    return
        raise AssertionError(f"No response containing {expected!r} for {command.split()[0]}")


def exercise(client, console):
    client.command("/register " + secrets.token_hex(10), "authenticated")
    client.command("/more", "permission")
    client.command("/pvp", "permission")
    client.command("/ft", "permission")
    console("group addperm default essentials.pvp essentials.freezetime essentials.timecmd")
    client.command("/pvp", "PvP toggled")
    client.command("/togglepvp EssFixture", "Permission denied")
    client.command("/togpvp", "PvP toggled")
    client.command("/timecmd 1s /sudo /help", "cannot be scheduled")
    client.command("/timecmd 1s /ft", "Time frozen.")
    client.command("/freezetime", "Time resumed.")
    client.command("/timecmd -r 10s /help", "Repeating command scheduled")
    client.command("/timecmd cancel", "Scheduled commands cancelled")
    console("group addperm default essentials.more essentials.find")
    console("itemban add 8")
    client.command("/find n 50", "(50)")
    client.command("/more", "Refilled the selected stack.")
    assert client.slots[0] == (2, 9999) and client.slots[1] == (3, 7), (client.slots[0], client.slots[1])
    client.command("/more", "empty or full")
    client.select(4)
    client.command("/more", "This item is banned.")
    client.command("/more all", "Refilled eligible stacks.")
    stacks = [client.slots[i] for i in range(5)]
    assert stacks == [(2, 9999), (3, 9999), (72, 4), (3509, 9999), (8, 5)], stacks
    client.command("/more all", "No stacks can be refilled.")
    client.select(2)
    client.command("/more", "Refilled the selected stack.")
    assert client.slots[2] == (72, 100), client.slots[2]
    console("group delperm default essentials.more")
    client.command("/more all", "permission")


def run(dist, fixture, root, ssc):
    print(f"Testing SSC={ssc}", flush=True)
    for name in ["libs", "runtimes"]:
        shutil.copytree(dist / name, root / name)
    for file in dist.glob("Vega.Server.*"):
        shutil.copyfile(file, root / file.name)
    for name in ["config", "ServerPlugins", "Save", "Worlds"]:
        (root / name).mkdir()
    for file in (dist / "config").glob("*.json"):
        shutil.copyfile(file, root / "config" / file.name)
    for file in (dist / "ServerPlugins").glob("Vega.Modules.*.dll"):
        shutil.copyfile(file, root / "ServerPlugins" / file.name)
    plugin = Path(__file__).resolve().parents[1] / "vega/bin/Release/net11.0/EssentialsPlus.dll"
    shutil.copyfile(plugin, root / "ServerPlugins" / plugin.name)
    world = root / "Worlds/fixture.wld"
    shutil.copyfile(fixture, world)
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    starter = [dict(slot=i, itemId=item, stack=count, prefix=0) for i, (item, count) in enumerate(STARTER)]
    for name, settings in [
        ("server", dict(defaultCulture="en-US", uiMode="plain", worldCacheEnabled=False, worldPath=None, port=port)),
        ("database", dict(provider="sqlite", sqlitePath="data/test.db", connectionString=None)),
        ("modules", dict(enabled=True)), ("security", dict(enabled=True)), ("debug-api", dict(enabled=False)),
        ("sandboxes", dict(enabled=False)), ("primary-character-persistence",
            dict(enabled=ssc, requireCharacterReady=ssc, starter=dict(health=100, mana=20, inventory=starter)))
    ]:
        path = root / "config" / (name + ".json")
        body = json.loads(path.read_text(encoding="utf-8-sig"))
        body.update(settings)
        path.write_text(json.dumps(body), encoding="utf-8")

    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("VEGA_")}
    env["VEGA_DEFAULT_CULTURE"] = "en-US"
    password = secrets.token_hex(12)
    log = root / "output.txt"
    with log.open("wb") as output:
        proc = subprocess.Popen([str(root / "Vega.Server.exe"), "--vega-ui=plain", "-world", str(world),
            "-savedirectory", str(root / "Save"), "-ip", "127.0.0.1", "-port", str(port),
            "-maxplayers", "2", "-password", password, "-noupnp"], cwd=root, env=env, stdin=subprocess.PIPE,
            stdout=output, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)

        def console(command):
            proc.stdin.write((command + "\n").encode("utf-16-le"))
            proc.stdin.flush()
            time.sleep(.6)

        try:
            deadline = time.monotonic() + 60
            while proc.poll() is None and time.monotonic() < deadline:
                if "NetworkReady" in log.read_text(encoding="utf-8-sig", errors="replace"):
                    break
                time.sleep(.2)
            else:
                raise TimeoutError("Vega did not start")
            with socket.create_connection(("127.0.0.1", port), timeout=8) as sock:
                sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                exercise(Client(sock, password), console)
            console("off")
            assert proc.wait(timeout=35) == 0
        finally:
            if proc.poll() is None:
                try:
                    console("exit-nosave")
                    proc.wait(timeout=5)
                except (subprocess.TimeoutExpired, BrokenPipeError):
                    proc.terminate()
                    proc.wait(timeout=5)
            proc.stdin.close()


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Do not disable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dist", type=Path, help="Clean Windows Vega.Server Release output")
    parser.add_argument("fixture", type=Path, help="Test world (.wld)")
    args = parser.parse_args()
    for ssc in (True, False):
        with TemporaryDirectory(prefix="more-", dir=Path(__file__).parent / "bin") as tmp:
            run(args.dist.resolve(), args.fixture.resolve(), Path(tmp).resolve(), ssc)
