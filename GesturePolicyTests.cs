using System;

namespace ActionCenterWheel
{
    internal static class GesturePolicyTests
    {
        private static int _count;

        private static int Main()
        {
            var policy = new GesturePolicy();
            Expect("notification list", policy.Decide(GestureZone.None, false, 120, 0), WheelAction.PassThrough, 0);
            Expect("expand", policy.Decide(GestureZone.QuickActions, false, 120, 10), WheelAction.Expand, 0);
            Expect("already expanded", policy.Decide(GestureZone.QuickActions, true, 120, 20), WheelAction.PassThrough, 0);
            Expect("collapse", policy.Decide(GestureZone.QuickActions, true, -120, 30), WheelAction.Collapse, 0);
            Expect("already collapsed", policy.Decide(GestureZone.QuickActions, false, -120, 40), WheelAction.PassThrough, 0);

            Expect("brightness priority when expanded", policy.Decide(GestureZone.Brightness, true, -120, 50), WheelAction.Brightness, -5);
            Expect("brightness works when collapsed", policy.Decide(GestureZone.Brightness, false, 360, 60), WheelAction.Brightness, 15);
            Expect("first brightness half notch is consumed", policy.Decide(GestureZone.Brightness, false, 60, 70), WheelAction.Brightness, 0);
            Expect("second brightness half notch counts", policy.Decide(GestureZone.Brightness, false, 60, 80), WheelAction.Brightness, 5);
            Expect("new partial brightness gesture", policy.Decide(GestureZone.Brightness, false, 90, 90), WheelAction.Brightness, 0);
            Expect("reversal discards residual brightness delta", policy.Decide(GestureZone.Brightness, false, -30, 100), WheelAction.Brightness, 0);
            Expect("new direction accumulates", policy.Decide(GestureZone.Brightness, false, -90, 110), WheelAction.Brightness, -5);

            Expect("partial quick action passes through", policy.Decide(GestureZone.QuickActions, false, 80, 120), WheelAction.PassThrough, 0);
            Expect("threshold triggers quick action", policy.Decide(GestureZone.QuickActions, false, 40, 130), WheelAction.Expand, 0);
            Expect("partial quick action after expand", policy.Decide(GestureZone.QuickActions, true, -70, 140), WheelAction.PassThrough, 0);
            Expect("leave quick actions", policy.Decide(GestureZone.None, true, -80, 150), WheelAction.PassThrough, 0);
            Expect("reenter quick actions with no residual", policy.Decide(GestureZone.QuickActions, true, -50, 160), WheelAction.PassThrough, 0);
            Expect("stale residual expires", policy.Decide(GestureZone.QuickActions, true, -70, 1000), WheelAction.PassThrough, 0);
            Expect("subsequent pending native collapse", policy.Decide(GestureZone.QuickActions, true, -50, 1010), WheelAction.Collapse, 0);

            Expect("brightness delta before leaving", policy.Decide(GestureZone.Brightness, false, 60, 1020), WheelAction.Brightness, 0);
            Expect("brightness residual does not expand", policy.Decide(GestureZone.QuickActions, false, 60, 1030), WheelAction.PassThrough, 0);
            Expect("quick-action residual does not brighten", policy.Decide(GestureZone.Brightness, false, 60, 1040), WheelAction.Brightness, 0);
            policy.Reset();
            Expect("explicit reset discards residual", policy.Decide(GestureZone.Brightness, false, 60, 1050), WheelAction.Brightness, 0);

            policy.Reset();
            Expect("before tick wrap", policy.Decide(GestureZone.Brightness, false, -80, int.MaxValue - 10), WheelAction.Brightness, 0);
            Expect("tick wrap keeps recent residual", policy.Decide(GestureZone.Brightness, false, -40, int.MinValue + 10), WheelAction.Brightness, -5);

            policy.Reset();
            Expect("scroll up on closed taskbar icon opens center", policy.Decide(GestureZone.TaskbarIcon, false, 120, 0), WheelAction.OpenCenter, 0);
            Expect("scroll up on open taskbar icon passes through", policy.Decide(GestureZone.TaskbarIcon, true, 120, 10), WheelAction.PassThrough, 0);
            Expect("scroll down on open taskbar icon closes center", policy.Decide(GestureZone.TaskbarIcon, true, -120, 20), WheelAction.CloseCenter, 0);
            Expect("scroll down on closed taskbar icon passes through", policy.Decide(GestureZone.TaskbarIcon, false, -120, 30), WheelAction.PassThrough, 0);
            Expect("partial taskbar open passes through", policy.Decide(GestureZone.TaskbarIcon, false, 80, 40), WheelAction.PassThrough, 0);
            Expect("reversal passes through and resets", policy.Decide(GestureZone.TaskbarIcon, false, -40, 50), WheelAction.PassThrough, 0);
            Expect("taskbar starts opening accumulation again", policy.Decide(GestureZone.TaskbarIcon, false, 40, 60), WheelAction.PassThrough, 0);
            Expect("quick actions do not inherit taskbar accumulation", policy.Decide(GestureZone.QuickActions, false, 80, 70), WheelAction.PassThrough, 0);
            Expect("taskbar does not inherit quick action accumulation", policy.Decide(GestureZone.TaskbarIcon, false, 40, 80), WheelAction.PassThrough, 0);
            Expect("taskbar opens when full notch accumulates", policy.Decide(GestureZone.TaskbarIcon, false, 80, 90), WheelAction.OpenCenter, 0);
            Expect("partial taskbar close passes through", policy.Decide(GestureZone.TaskbarIcon, true, -80, 100), WheelAction.PassThrough, 0);
            Expect("taskbar closes when full notch accumulates", policy.Decide(GestureZone.TaskbarIcon, true, -40, 110), WheelAction.CloseCenter, 0);
            Expect("start taskbar close before external close", policy.Decide(GestureZone.TaskbarIcon, true, -80, 120), WheelAction.PassThrough, 0);
            Expect("external close cancels accumulated taskbar close", policy.Decide(GestureZone.TaskbarIcon, false, -40, 130), WheelAction.PassThrough, 0);
            Expect("reopened center starts fresh taskbar close", policy.Decide(GestureZone.TaskbarIcon, true, -40, 140), WheelAction.PassThrough, 0);

            Console.WriteLine("Gesture policy: {0} checks passed.", _count);
            return 0;
        }

        private static void Expect(string name, WheelDecision actual, WheelAction action, int brightnessDelta)
        {
            if (actual.Action != action || actual.BrightnessDelta != brightnessDelta
                || actual.ConsumesWheel != (action != WheelAction.PassThrough))
            {
                throw new InvalidOperationException(string.Format("{0}: expected {1}/{2}, got {3}/{4} (consumes {5})",
                    name, action, brightnessDelta, actual.Action, actual.BrightnessDelta, actual.ConsumesWheel));
            }

            _count++;
        }
    }
}
