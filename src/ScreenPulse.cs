using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ZoomHelper
{
    internal sealed class ZoomPulseTarget
    {
        internal readonly IntPtr Window;
        internal readonly uint ProcessId;
        internal readonly Rect Frame;
        internal readonly Rect Outline;

        internal ZoomPulseTarget(IntPtr window, Rect frame, IEnumerable<Rect> panels)
        {
            Window = window;
            ProcessId = ZoomWindows.ProcessId(window);
            Frame = frame;
            var bounds = panels.Select(panel => Rect.Intersect(frame, panel))
                .Where(panel => !panel.IsEmpty && panel.Width >= 12 && panel.Height >= 12)
                .Distinct().ToList();
            // The same list can be exposed through nested accessibility controls.
            var outer = bounds.FirstOrDefault(panel => bounds.All(panel.Contains));
            Outline = outer.Width > 0 ? outer : frame;
        }

        internal bool IsCurrent()
        {
            return ProcessId != 0 && ZoomWindows.ProcessId(Window) == ProcessId &&
                ZoomWindows.VisibleBounds(Window) == Frame;
        }
    }

    internal sealed class ScreenPulse : IDisposable
    {
        private const int ExtendedStyle = -20;
        private const int PassThroughNoActivate = 0x08000000 | 0x00000080 | 0x00000020;
        private const uint NoActivate = 0x0010;
        private const uint NoZOrder = 0x0004;
        private const int GlowPadding = 14;
        private const double GlowStroke = 5;
        private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(720);
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly Stopwatch elapsed = new Stopwatch();
        private Window overlay;
        private ZoomPulseTarget activeTarget;

        internal event Action<bool> ActivityChanged;

        internal ScreenPulse()
        {
            timer.Tick += delegate
            {
                if (elapsed.Elapsed >= Duration || !activeTarget.IsCurrent())
                    Stop();
            };
        }

        internal void Play(ZoomPulseTarget target)
        {
            Stop();
            if (!target.IsCurrent())
                return;

            if (overlay == null)
                overlay = CreateOverlay();
            var handle = new WindowInteropHelper(overlay).EnsureHandle();
            overlay.Show();

            // Keep the frame immediately above Zoom in the window stack.
            IntPtr previous = ZoomWindows.WindowAbove(target.Window);
            uint flags = NoActivate | (previous == handle ? NoZOrder : 0u);
            Rect outline = target.Outline;
            int left = (int)Math.Ceiling(outline.Left) - GlowPadding;
            int top = (int)Math.Ceiling(outline.Top) - GlowPadding;
            int right = (int)Math.Floor(outline.Right) + GlowPadding;
            int bottom = (int)Math.Floor(outline.Bottom) + GlowPadding;
            if (!SetWindowPos(handle, previous, left, top, right - left, bottom - top, flags))
            {
                overlay.Hide();
                return;
            }

            var border = (Border)overlay.Content;
            Matrix fromPixels = HwndSource.FromHwnd(handle).CompositionTarget.TransformFromDevice;
            double x = fromPixels.M11;
            double y = fromPixels.M22;
            // Center the stroke on the target outline, leaving room for the halo.
            double inset = GlowPadding - GlowStroke / 2;
            border.Margin = new Thickness(inset * x, inset * y, inset * x, inset * y);
            border.BorderThickness = new Thickness(GlowStroke * x, GlowStroke * y, GlowStroke * x, GlowStroke * y);
            ((BlurEffect)border.Effect).Radius = (GlowPadding - 1) * Math.Min(x, y);

            var animation = new DoubleAnimationUsingKeyFrames();
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(Duration)));
            border.BeginAnimation(UIElement.OpacityProperty, animation);
            activeTarget = target;
            elapsed.Restart();
            timer.Start();
            NotifyActivity(true);
        }

        internal void Stop()
        {
            if (activeTarget == null)
                return;

            timer.Stop();
            elapsed.Stop();
            activeTarget = null;
            overlay.Hide();
            ((Border)overlay.Content).BeginAnimation(UIElement.OpacityProperty, null);
            NotifyActivity(false);
        }

        private void NotifyActivity(bool active)
        {
            var changed = ActivityChanged;
            if (changed != null)
                changed(active);
        }

        public void Dispose()
        {
            Stop();
            if (overlay != null)
                overlay.Close();
        }

        private static Window CreateOverlay()
        {
            var result = new Window
            {
                WindowStyle = WindowStyle.None,
                WindowStartupLocation = WindowStartupLocation.Manual,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowActivated = false,
                ShowInTaskbar = false,
                IsHitTestVisible = false,
                Focusable = false,
                Content = new Border
                {
                    BorderBrush = (Brush)Application.Current.FindResource("RenamedBlue"),
                    Effect = new BlurEffect(),
                    Opacity = 0
                }
            };
            result.SourceInitialized += delegate
            {
                var handle = new WindowInteropHelper(result).Handle;
                SetWindowLong(handle, ExtendedStyle, GetWindowLong(handle, ExtendedStyle) | PassThroughNoActivate);
            };
            return result;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr window, int index, int style);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr order, int x, int y, int width, int height, uint flags);
    }
}
