using System;

namespace EssentialsPlus.Extensions
{
    public static class IntExtensions
    {
        public static string GetIndex(this int number)
        {
            long absNumber = Math.Abs((long)number);
            long lastTwo = absNumber % 100;
            long last = absNumber % 10;

            if (lastTwo >= 11 && lastTwo <= 13)
                return $"{number}th";

            return last switch
            {
                1 => $"{number}st",
                2 => $"{number}nd",
                3 => $"{number}rd",
                _ => $"{number}th"
            };
        }
    }
}
