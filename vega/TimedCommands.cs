using Vega.Contracts.Commands;
using Vega.Contracts.Players;
using Vega.PluginSdk;

namespace EssentialsPlus;

internal sealed class TimedCommands
{
    private const int MaxTotal = 64, MaxPerSession = 4, MaxStarts = 2;
    private readonly Lock gate = new();
    private readonly List<Job> jobs = [];

    private sealed record Job(PlayerSessionId Session, Guid Login, int Delay, bool Repeat, DeferredPlayerCommand Execute, Action? OnFailure)
    {
        internal long Due;
        internal Task<CommandExecutionStatus>? Running;
    }

    internal static bool Parse(IReadOnlyList<string> args, out int start, out int delay, out bool repeat)
    {
        delay = start = 0;
        repeat = false;
        while (start < args.Count && args[start].StartsWith('-'))
        {
            if (!args[start].Equals("-r", StringComparison.OrdinalIgnoreCase) &&
                !args[start].Equals("-repeat", StringComparison.OrdinalIgnoreCase)) return false;
            repeat = true;
            start++;
        }
        if (start + 1 >= args.Count) return false;
        string time = args[start++];
        const int max = int.MaxValue / 1000;
        int number = 0, seconds = 0;
        bool digits = false;
        foreach (char c in time)
        {
            if (char.IsAsciiDigit(c))
            {
                number = number * 10 + (c - '0');
                if (number > max) return false;
                digits = true;
                continue;
            }
            int unit = c switch { 's' => 1, 'm' => 60, 'h' => 3600, 'd' => 86400, _ => 0 };
            if (!digits || unit == 0 || number > (max - seconds) / unit) return false;
            seconds += number * unit;
            digits = false;
            number = 0;
        }
        if (digits || seconds == 0 || string.IsNullOrWhiteSpace(args[start])) return false;
        delay = seconds * 1000;
        return true;
    }

    internal bool Add(PlayerSessionId session, Guid login, long now, int delay, bool repeat, DeferredPlayerCommand execute,
        Action? onFailure = null)
    {
        lock (gate)
        {
            if (jobs.Count >= MaxTotal || jobs.Count(job => job.Session == session) >= MaxPerSession) return false;
            jobs.Add(new(session, login, delay, repeat, execute, onFailure) { Due = now + delay });
            return true;
        }
    }

    internal void Cancel(PlayerSessionId session, Guid? login = null)
    {
        lock (gate)
            jobs.RemoveAll(job => job.Session == session && (login is null || login == job.Login));
    }

    // The SDK calls Tick on the game thread. Never wait for I/O here, overlap repeats or catch up missed periods.
    internal void Tick(long now)
    {
        List<Action>? failures = null;
        for (int started = 0; started < MaxStarts; started++)
        {
            Job? next = null;
            lock (gate)
            {
                for (int i = jobs.Count - 1; i >= 0; i--)
                {
                    var job = jobs[i];
                    if (job.Running is { } task)
                    {
                        if (!task.IsCompleted) continue;
                        bool failed = !task.IsCompletedSuccessfully || task.Result != CommandExecutionStatus.Success;
                        if (failed || !job.Repeat)
                        {
                            if (failed && job.OnFailure is { } report) (failures ??= []).Add(report);
                            jobs.RemoveAt(i);
                            continue;
                        }
                        job.Running = null;
                    }
                    if (job.Due <= now && (next is null || job.Due <= next.Due)) next = job;
                }
            }
            if (next is null) break;
            next.Due = now + next.Delay;
            next.Running = next.Execute().AsTask();
        }
        if (failures is not null) foreach (var report in failures) report();
    }
}
