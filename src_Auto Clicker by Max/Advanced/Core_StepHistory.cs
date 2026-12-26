using System;
using System.Collections.Generic;

namespace ModernAutoClicker.Advanced
{
    /// <summary>
    /// Earlier versions of one script's step list, for Ctrl+Z. The table records the list after every change the user makes;
    /// only copies are kept here, so later edits never reach them. Lives with the script while the app is open, never saved.
    /// </summary>
    public class StepHistory
    {
        private const int MaxVersions = 50;
        private const int SameEditMs = 1500; // Typing 1, 2, 0 into one box is one change

        public class Version
        {
            public List<MacroStep> Steps;
            public int SpeedPercent;
        }

        // Everything about a step the user can change. The base times follow HoldMs and DelayMs, ColorHex follows TargetColor.
        private static readonly Func<MacroStep, object>[] Fields =
        {
            s => s.Name, s => s.ActionType, s => s.Enabled, s => s.StartPoint, s => s.EndPoint,
            s => s.HoldMs, s => s.DelayMs, s => s.DelayUnit, s => s.RepeatCount, s => s.ScrollStep, s => s.DragButton,
            s => s.KeyData, s => s.Note, s => s.TargetColor, s => s.Tolerance,
            s => s.WindowTitle, s => s.ProcessName, s => s.RelativeToWindow, s => s.WindowIndex,
            s => s.ImageBase64, s => s.Similarity, s => s.TimeoutSec, s => s.GiveUpSec,
            s => s.RepeatTimerMode, s => s.RepeatTimerSeconds, s => s.PressClickMode, s => s.PressClickOrder,
            s => s.IfTrueStep, s => s.IfFalseStep, s => s.GiveUpStep, s => s.RepeatTimerTargetStep
        };
        private const int JumpFields = 4; // The last ones: step numbers, which also change when another step is added or removed

        private const int NoField = -1;
        private const int SeveralFields = -2;
        private const int PidField = -3;

        private readonly List<Version> _earlier = new List<Version>();
        private Version _current = new Version { Steps = new List<MacroStep>(), SpeedPercent = 100 };
        private int _lastEditStep = -1;
        private int _lastEditField = NoField;
        private int _lastEditTick;

        /// <summary>
        /// Every copy kept, for changes that must reach the past too: a renamed script, a replaced target window.
        /// </summary>
        public IEnumerable<MacroStep> AllSteps
        {
            get
            {
                foreach (Version v in _earlier) foreach (MacroStep s in v.Steps) yield return s;
                foreach (MacroStep s in _current.Steps) yield return s;
            }
        }

        /// <summary>
        /// Takes the list as it is now without making it something to undo.
        /// </summary>
        public void Accept(List<MacroStep> steps, int speedPercent)
        {
            _current = Copy(steps, speedPercent, _current.Steps);
            _lastEditStep = -1;
        }

        public void Record(List<MacroStep> steps, int speedPercent)
        {
            int step, field;
            if (!Compare(_current.Steps, steps, out step, out field)) return;

            bool sameEdit = step >= 0 && field >= 0 && step == _lastEditStep && field == _lastEditField &&
                            unchecked(Environment.TickCount - _lastEditTick) < SameEditMs;
            if (!sameEdit)
            {
                _earlier.Add(_current);
                if (_earlier.Count > MaxVersions) _earlier.RemoveAt(0);
            }
            _current = Copy(steps, speedPercent, _current.Steps);
            _lastEditStep = step;
            _lastEditField = field;
            _lastEditTick = Environment.TickCount;
        }

        /// <summary>
        /// Goes back one change. Null when there is nothing to undo.
        /// </summary>
        public Version Undo()
        {
            while (_earlier.Count > 0)
            {
                Version previous = _earlier[_earlier.Count - 1];
                _earlier.RemoveAt(_earlier.Count - 1);

                int step, field;
                bool differs = Compare(_current.Steps, previous.Steps, out step, out field);
                _current = previous;
                _lastEditStep = -1;
                if (differs) return new Version { Steps = Copy(previous.Steps, previous.SpeedPercent, null).Steps, SpeedPercent = previous.SpeedPercent };
            }
            return null;
        }

        /// <summary>
        /// Position of the first step that is not the same in both lists. A step that only jumps to another number counts when nothing else changed.
        /// </summary>
        public static int FirstDifference(List<MacroStep> a, List<MacroStep> b)
        {
            int shared = Math.Min(a.Count, b.Count);
            for (int i = 0; i < shared; i++) if (ChangedField(a[i], b[i], Fields.Length - JumpFields) != NoField) return i;
            if (a.Count == b.Count) for (int i = 0; i < shared; i++) if (ChangedField(a[i], b[i]) != NoField) return i;
            return shared;
        }

        // A step that is still the same shares its copy with the version before: a long list does not take its full size again for every change
        private static Version Copy(List<MacroStep> steps, int speedPercent, List<MacroStep> before)
        {
            List<MacroStep> copies = new List<MacroStep>(steps.Count);
            for (int i = 0; i < steps.Count; i++)
            {
                MacroStep s = steps[i];
                MacroStep old = before != null && i < before.Count ? before[i] : null;
                bool same = old != null && old.WindowHwnd == s.WindowHwnd && old.TargetPid == s.TargetPid &&
                            old.BaseHoldMs == s.BaseHoldMs && old.BaseDelayMs == s.BaseDelayMs && ChangedField(old, s) == NoField;
                copies.Add(same ? old : s.Clone());
            }
            return new Version { Steps = copies, SpeedPercent = speedPercent };
        }

        // step and field name the change when it is a single value of a single step, both are -1 or below otherwise
        private static bool Compare(List<MacroStep> before, List<MacroStep> after, out int step, out int field)
        {
            step = -1;
            field = NoField;
            if (before.Count != after.Count) return true;

            bool differs = false;
            for (int i = 0; i < before.Count; i++)
            {
                int changed = ChangedField(before[i], after[i]);
                if (changed == NoField) continue;
                if (differs)
                {
                    step = -1;
                    return true;
                }
                differs = true;
                step = i;
                field = changed;
            }
            return differs;
        }

        private static int ChangedField(MacroStep a, MacroStep b)
        {
            return ChangedField(a, b, Fields.Length);
        }

        private static int ChangedField(MacroStep a, MacroStep b, int fieldCount)
        {
            int changed = NoField;
            for (int i = 0; i < fieldCount; i++)
            {
                if (Equals(Fields[i](a), Fields[i](b))) continue;
                if (changed != NoField) return SeveralFields;
                changed = i;
            }
            // Two windows of two processes can differ in nothing else. An unknown process that became known is not a change.
            if (changed == NoField && a.TargetPid != b.TargetPid && a.TargetPid != 0 && b.TargetPid != 0) return PidField;
            return changed;
        }
    }
}