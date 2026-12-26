using System;
using System.Collections.Generic;

namespace ModernAutoClicker.Advanced
{
    public class MacroProfile
    {
        public string Name { get; set; }
        public bool IsCombine { get; set; }
        public int LoopCount { get; set; } // 0 = Infinite, > 0 = N times
        public int RandomIntervalMs { get; set; } // ± N ms deviation
        public int RandomJitterPx { get; set; } // ± N px coordinate offset radius
        public int SpeedPercent { get; set; } // Runtime & script scale speed % (default 100)
        public string DefaultWindowTitle { get; set; }
        public string DefaultProcessName { get; set; }
        public bool DefaultRelativeToWindow { get; set; }
        public int DefaultWindowIndex { get; set; }
        [System.Xml.Serialization.XmlIgnore]
        public uint DefaultTargetPid { get; set; }
        public List<MacroStep> Steps { get; set; }
        [System.Xml.Serialization.XmlIgnore]
        public StepHistory History { get; private set; } // Ctrl+Z, for as long as the app is open

        public MacroProfile()
        {
            Name = "New Macro Profile";
            IsCombine = false;
            LoopCount = 0;
            RandomIntervalMs = 0;
            RandomJitterPx = 0;
            SpeedPercent = 100;
            DefaultWindowTitle = "";
            DefaultProcessName = "";
            DefaultRelativeToWindow = false;
            DefaultWindowIndex = 0;
            DefaultTargetPid = 0;
            Steps = new List<MacroStep>();
            History = new StepHistory();
        }

        // The steps together with the versions of them Ctrl+Z can bring back
        public IEnumerable<MacroStep> StepsAndHistory()
        {
            if (Steps != null) foreach (MacroStep s in Steps) yield return s;
            foreach (MacroStep s in History.AllSteps) yield return s;
        }

        public int CalculateEstimatedCycleMs(List<MacroProfile> allProfiles = null, HashSet<string> visited = null)
        {
            int total = 0;
            if (Steps == null) return 0;
            if (visited == null) visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(Name)) visited.Add(Name);

            foreach (MacroStep s in Steps)
            {
                if (s.Enabled)
                {
                    if (s.ActionType == MacroActionType.RunScript && allProfiles != null)
                    {
                        MacroProfile target = null;
                        foreach (MacroProfile p in allProfiles)
                        {
                            if (string.Equals(p.Name, s.KeyData, StringComparison.OrdinalIgnoreCase))
                            {
                                target = p;
                                break;
                            }
                        }
                        if (target != null && target != this && !visited.Contains(target.Name ?? ""))
                        {
                            total += (target.CalculateEstimatedCycleMs(allProfiles, visited) + s.DelayMs) * Math.Max(1, s.RepeatCount);
                        }
                        else
                        {
                            total += s.DelayMs * Math.Max(1, s.RepeatCount);
                        }
                    }
                    else if (s.ActionType == MacroActionType.RepeatTimer)
                    {
                        if (s.RepeatTimerMode == 1)
                        {
                            total += s.RepeatTimerSeconds * 1000;
                        }
                        else
                        {
                            total += s.DelayMs * Math.Max(1, s.RepeatCount);
                        }
                    }
                    else
                    {
                        int stepTime = (s.HoldMs + s.DelayMs) * Math.Max(1, s.RepeatCount);
                        total += stepTime;
                    }
                }
            }
            return total;
        }
    }
}
