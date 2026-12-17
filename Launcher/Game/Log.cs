using HarmonyLib;
using StardewValley;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Launcher;

[Harmony]
internal class Log
{
    public static void It(string message)
    {
        Console.WriteLine(message);
    }
    public static void Setup()
    {
        var harmony = new Harmony("Launcher");
        var DefaultLogger = typeof(MainActivity).Assembly.GetType("StardewValley.Logging.DefaultLogger");
        if (DefaultLogger is null)
            return;
        var LogImpl = AccessTools.Method(DefaultLogger, "LogImpl");
        if (LogImpl is null)
            return;
        harmony.Patch(LogImpl, prefix: AccessTools.Method(typeof(Log), nameof(PrefixLogImpl)));
    }
    static void PrefixLogImpl(string level, string message, Exception exception = null)
    {
        if (exception is not null)
            Console.WriteLine($"LogImpl(level: {level}, msg: {message}, ex: {exception})");
        else
            Console.WriteLine($"LogImpl(level: {level}, msg: {message})");
    }
}
