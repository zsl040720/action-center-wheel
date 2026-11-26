using System;
using System.Windows;
using System.Windows.Automation;

namespace ActionCenterWheel
{
    // Only used on ShellWorker's UI Automation thread.
    internal sealed class PanelBlankArea
    {
        private IntPtr measuredHost;
        private uint measuredPid, measuredDpi;
        private Rect measuredPanel = Rect.Empty;
        private double? expandedTop, sampleTop;
        private string expandedSignature;
        private int sampleTime;
        private readonly ColdLayoutProbe cold = new ColdLayoutProbe();
        private AutomationElement notificationList;
        private CacheRequest notificationSnapshot;

        private static readonly Condition NotificationListSelector = new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "MainListView"),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
            new PropertyCondition(AutomationElement.ClassNameProperty, "ListView"));
        private static readonly Condition EmptyTextType = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ClassNameProperty, "TextBlock"));

        internal void Observe(IntPtr host, Rect panel, double toggleTop, bool expanded)
        {
            uint pid = ShellWindow.Pid(host);
            uint dpi = ShellWindow.Dpi(host);
            if (measuredHost != host || measuredPid != pid || measuredDpi != dpi || measuredPanel != panel)
            {
                InvalidateLayout();
                measuredHost = host;
                measuredPid = pid;
                measuredDpi = dpi;
                measuredPanel = panel;
            }

            if (!expanded)
            {
                sampleTop = null;
                return;
            }
            if (!sampleTop.HasValue || sampleTop.Value != toggleTop)
            {
                sampleTop = toggleTop;
                sampleTime = Environment.TickCount;
                return;
            }
            // Accept expansion geometry only after the native panel has settled.
            if (unchecked(Environment.TickCount - sampleTime) >= 90 && expandedTop != toggleTop)
            {
                expandedTop = toggleTop;
                expandedSignature = ColdLayoutProbe.CurrentSignature();
            }
        }

        internal Rect Compute(AutomationElement root, IntPtr host, Rect panel, double collapsedTop, bool refresh = false)
        {
            if (host != measuredHost ||
                panel != measuredPanel || ShellWindow.Pid(host) != measuredPid || ShellWindow.Dpi(host) != measuredDpi)
                return Rect.Empty;
            if (expandedTop.HasValue && expandedSignature != ColdLayoutProbe.CurrentSignature())
                InvalidateLayout();
            double? top = expandedTop ?? cold.Estimate(root, collapsedTop, refresh);
            if (!top.HasValue || top.Value >= collapsedTop) return Rect.Empty;
            return BorrowedBlank.Compute(panel, collapsedTop, top, OccupiedBottom(root, panel, collapsedTop));
        }

        internal void InvalidateLayout()
        {
            expandedTop = sampleTop = null;
            expandedSignature = null;
            cold.Reset();
        }

        internal void Detached()
        {
            sampleTop = null;
            cold.Reset();
            ResetNotificationProbe();
        }

        private void ResetNotificationProbe() { notificationList = null; }

        private double? OccupiedBottom(AutomationElement root, Rect panel, double collapsedTop)
        {
            if (notificationList == null)
                notificationList = root.FindFirst(TreeScope.Children, NotificationListSelector);
            if (notificationList == null) return EmptyNotificationBottom(root, panel, collapsedTop);

            if (notificationSnapshot == null) notificationSnapshot = CreateNotificationSnapshot();
            AutomationElement snapshot;
            try { snapshot = notificationList.GetUpdatedCache(notificationSnapshot); }
            catch (ElementNotAvailableException) { ResetNotificationProbe(); return null; }

            var info = snapshot.Cached;
            if (info.IsOffscreen) return EmptyNotificationBottom(root, panel, collapsedTop);
            Rect viewport = info.BoundingRectangle;
            object scrollable = snapshot.GetCachedPropertyValue(ScrollPattern.VerticallyScrollableProperty, true);
            object viewSize = snapshot.GetCachedPropertyValue(ScrollPattern.VerticalViewSizeProperty, true);
            if (!(scrollable is bool) || (bool)scrollable || !(viewSize is double) || (double)viewSize < 100 ||
                viewport.IsEmpty || !viewport.IntersectsWith(panel) || viewport.Bottom > collapsedTop + 1.0)
                return null;

            double bottom = panel.Top;
            AutomationElementCollection groups = snapshot.CachedChildren;
            if (groups == null) return EmptyNotificationBottom(root, panel, collapsedTop);
            foreach (AutomationElement item in groups)
            {
                var child = item.Cached;
                if (child.ControlType != ControlType.Group || child.ClassName != "ListViewHeaderItem" ||
                    child.IsOffscreen || child.BoundingRectangle.IsEmpty ||
                    !child.BoundingRectangle.IntersectsWith(viewport))
                    return null;
                bottom = Math.Max(bottom, child.BoundingRectangle.Bottom);
            }
            return bottom;
        }

        private static CacheRequest CreateNotificationSnapshot()
        {
            var request = new CacheRequest
            {
                TreeScope = TreeScope.Element | TreeScope.Children,
                TreeFilter = Automation.ControlViewCondition,
                AutomationElementMode = AutomationElementMode.None
            };
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.ClassNameProperty);
            request.Add(ScrollPattern.VerticallyScrollableProperty);
            request.Add(ScrollPattern.VerticalViewSizeProperty);
            return request;
        }

        private static double? EmptyNotificationBottom(AutomationElement root, Rect panel, double collapsedTop)
        {
            var byId = new AndCondition(EmptyTextType, new OrCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, "NoNotificationsTextBlock"),
                new PropertyCondition(AutomationElement.AutomationIdProperty, "NoNotificationsText")));
            AutomationElement message = root.FindFirst(TreeScope.Descendants, byId);
            if (message == null)
            {
                // Only match captions directly on the shell root, never inside a notification card.
                var byName = new AndCondition(EmptyTextType, new OrCondition(
                    new PropertyCondition(AutomationElement.NameProperty, "没有新通知"),
                    new PropertyCondition(AutomationElement.NameProperty, "沒有新的通知"),
                    new PropertyCondition(AutomationElement.NameProperty, "沒有新通知"),
                    new PropertyCondition(AutomationElement.NameProperty, "No new notifications", PropertyConditionFlags.IgnoreCase)));
                message = root.FindFirst(TreeScope.Children, byName);
            }
            if (message == null || message.Current.IsOffscreen) return null;
            Rect box = message.Current.BoundingRectangle;
            return !box.IsEmpty && box.IntersectsWith(panel) && box.Bottom <= collapsedTop ? (double?)box.Bottom : null;
        }
    }
}
