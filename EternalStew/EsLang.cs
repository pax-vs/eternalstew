using System;
using Vintagestory.API.Config;

namespace EternalStew
{
    internal static class EsLang
    {
        public static string Get(string key, params object[] args)
        {
            return Lang.Get(key, args);
        }

        public static string FormatDurationShort(int durationSec)
        {
            int seconds = Math.Max(0, durationSec);
            if (seconds < 60)
            {
                return Lang.Get("eternalstew:duration-seconds", seconds);
            }

            int minutes = seconds / 60;
            int remainingSeconds = seconds % 60;
            if (remainingSeconds == 0)
            {
                return Lang.Get("eternalstew:duration-minutes", minutes);
            }

            return Lang.Get(
                "eternalstew:duration-minutes-seconds",
                minutes,
                remainingSeconds.ToString("00"));
        }

        public static string FormatWarmth(float warmBonus)
        {
            return Lang.Get(
                "eternalstew:effect-warmth",
                warmBonus.ToString("0.#"));
        }

        public static string FormatHungerRate(float hungerBonus, int durationSec)
        {
            return Lang.Get(
                "eternalstew:effect-hunger-rate",
                (hungerBonus * 100f).ToString("0.#"),
                FormatDurationShort(durationSec));
        }
    }
}
