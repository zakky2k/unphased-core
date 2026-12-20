// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Diagnostics;
static class Timings {
#if PLUGIN_DOCK
    public static void Read(long start) { }
    public static void Paint(long start) { }
    public static void Copy(long start) { }
    public static void Report() { }
#else
    [ThreadStatic] static List<double>? paints;
    public static void Paint(long start) => (paints ??= new()).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    [ThreadStatic] static List<double>? reads;
    [ThreadStatic] static List<double>? copies;
    public static void Read(long start) => (reads ??= new()).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    public static void Copy(long start) => (copies ??= new()).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    public static void Report() {
        static void Print(string name,List<double>? values) {
            if(values == null || values.Count == 0) return;
            values.Sort();
            Console.WriteLine($"{name} n={values.Count} median={values[values.Count/2]:F3} p95={values[(int)(values.Count*.95)]:F3} ms");
            values.Clear();
        }
        Print("read",reads);
        Print("copy",copies);
        Print("paint",paints);
    }
#endif
}
