// agy-cua-pointer entry point: one JSON object per line on stdin, one JSON object per line on stdout.
//
//   {"id":1,"method":"pointer","x":1234,"y":567}
//   {"id":2,"method":"pointer","x":1234,"y":567,"gesture":"click","awaitDispatch":true}
//   {"id":3,"method":"pointer","x":1234,"y":567,"gesture":"drag","toX":1500,"toY":900,"durationMs":600}
//   {"id":4,"method":"border","hwnd":123456}
//   {"id":5,"method":"border","hwnd":0}      // clear the border
//   {"id":6,"method":"settle"}
//   {"id":7,"method":"clear"}
//   {"id":8,"method":"ping"}
//   {"id":9,"method":"shutdown"}
//
// Answers: {"id":N,"ok":true,"result":{...}} or {"id":N,"ok":false,"error":{"code":...,"message":...}}.
// An instruction with "awaitDispatch":true is answered only once the pointer has arrived, so the caller can
// post the real SendInput/PostMessage at the exact moment the little dart lands.
//
// Nothing here ever takes focus, swallows a click or captures the pointer: the two overlay windows are
// WS_POPUP + WS_EX_NOACTIVATE|TOOLWINDOW|TRANSPARENT, hit-test transparent, and invisible to screen capture.
// Drawing never fails an instruction; a vanished window simply draws no border.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace AgyCua.Overlay
{
    internal static class Program
    {
        private const int Margin = 90;              // physical pixels of headroom around the dot
        private const int BadgeHeadroomRight = 320; // physical pixels reserved for action pill badge
        private const int BadgeHeadroomBottom = 140;
        private const int PointerIdleMs = 30000;    // how long the dot lingers after its last move
        private const int BorderIdleMs = 60000;     // how long the border lingers after its last use
        private const int FadeMs = 900;

        private static bool excludeFromCapture = true;
        private static bool borderEnabled = true;
        private static Color currentColor = Color.FromArgb(255, 59, 130, 246);
        private static double currentDotSize = 14.0;
        private static bool currentShowRing = true;
        private static bool currentShowBadge = true;

        private static readonly object WriteLock = new object();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static StreamWriter utf8Out;

        private static Dispatcher dispatcher;
        private static OverlayWindow pointerLayer;
        private static OverlayWindow borderLayer;
        private static PreviewWindow previewLayer;
        private static VirtualPointer pointer;
        private static WindowBorder border;
        private static DispatcherTimer borderWatch;
        private static DispatcherTimer pointerWatch;
        private static DispatcherTimer pointerIdle;
        private static DispatcherTimer borderIdle;
        private static DispatcherTimer settleDelay;
        private static bool borderShownOnce;

        private static IntPtr borderTarget = IntPtr.Zero;
        private static IntPtr pointerTargetHwnd = IntPtr.Zero;
        private static bool pointerActive;
        private static bool pointerGliding;
        private static bool pointerVisible;
        private static bool borderVisible;
        private static bool hasPosition;
        private static bool pointerHasLocalOffset;
        private static double lastX, lastY;
        private static double pointerLocalX, pointerLocalY;
        private static string pointerLastLabel;
        private static int pointerFadeGen;
        private static int borderFadeGen;
        private static int pointerGlideGen;
        private static bool shuttingDown;

        [STAThread]
        internal static int Main(string[] args)
        {
            excludeFromCapture = true;
            bool showBorder = true;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--capture", StringComparison.OrdinalIgnoreCase)) excludeFromCapture = false;
                if (string.Equals(args[i], "--no-border", StringComparison.OrdinalIgnoreCase)) showBorder = false;
            }

            utf8Out = new StreamWriter(Console.OpenStandardOutput(), Utf8NoBom) { AutoFlush = true };

            try { Native.SetProcessDpiAwarenessContext(Native.DPI_PER_MONITOR_AWARE_V2); }
            catch (Exception) { }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            dispatcher = Dispatcher.CurrentDispatcher;

            pointerLayer = new OverlayWindow("agy-cua pointer", excludeFromCapture);
            pointer = new VirtualPointer();
            pointerLayer.Root.Children.Add(pointer);
            pointerLayer.Hide();

            if (showBorder)
            {
                borderLayer = new OverlayWindow("agy-cua border", excludeFromCapture);
                border = new WindowBorder();
                borderLayer.Root.Children.Add(border);
                borderLayer.Hide();
            }
            borderEnabled = showBorder;
            // previewLayer is constructed lazily on first non-zero preview request so idle sessions create 0 extra HwndSources.
            previewLayer = null;

            pointerIdle = NewTimer(PointerIdleMs, OnPointerIdle);
            borderIdle = NewTimer(BorderIdleMs, OnBorderIdle);
            borderWatch = NewTimer(16, OnBorderWatch);
            borderWatch.Stop();
            pointerWatch = NewTimer(50, OnPointerWatch);
            pointerWatch.Stop();
            settleDelay = NewTimer(1000, OnSettleDelay);
            settleDelay.Stop();

            var reader = new Thread(ReadLoop);
            reader.IsBackground = true;
            reader.Name = "agy-cua-pointer-stdin";
            reader.Start();

            Announce();

            try { app.Run(); }
            catch (Exception failure) { WriteError(-1, "FAILED", failure.Message); }
            finally { Shutdown(0); }
            return 0;
        }

        private static DispatcherTimer NewTimer(int milliseconds, EventHandler tick)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Render, dispatcher);
            timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
            timer.Tick += tick;
            return timer;
        }

        private static void Announce()
        {
            var payload = new Dictionary<string, object>();
            payload["event"] = "ready";
            payload["pid"] = System.Diagnostics.Process.GetCurrentProcess().Id;
            payload["dpiAware"] = true;
            WriteLine(Json.Serialize(payload));
        }

        // ---- standard input -------------------------------------------------------------

        private static void ReadLoop()
        {
            try
            {
                using (var reader = new StreamReader(Console.OpenStandardInput(), Utf8NoBom))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string copy = line.Trim();
                        if (copy.Length == 0) continue;
                        dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate { HandleLine(copy); }));
                    }
                }
            }
            catch (Exception) { }
            try { dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate { Shutdown(0); })); }
            catch (Exception) { }
        }

        private static void HandleLine(string line)
        {
            long id = -1;
            try
            {
                var message = Json.DeserializeObject(line) as Dictionary<string, object>;
                if (message == null) { WriteError(-1, "BAD_REQUEST", "not a JSON object"); return; }
                id = ToLong(message, "id", -1);
                string method = ToText(message, "method");
                if (method == null) { WriteError(id, "BAD_REQUEST", "missing method"); return; }

                switch (method)
                {
                    case "ping": Reply(id, new Dictionary<string, object> { { "pong", true } }); return;
                    case "config": HandleConfig(id, message); return;
                    case "pointer": HandlePointer(id, message); return;
                    case "border": HandleBorder(id, message); return;
                    case "preview": HandlePreview(id, message); return;
                    case "preview_clear": HandlePreviewClear(id); return;
                    case "settle": HandleSettle(id, message); return;
                    case "clear": Clear(true); Reply(id, new Dictionary<string, object> { { "cleared", true } }); return;
                    case "shutdown": Reply(id, new Dictionary<string, object> { { "shutdown", true } }); dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Shutdown(0); })); return;
                    default: WriteError(id, "UNKNOWN_METHOD", "unknown method: " + method); return;
                }
            }
            catch (Exception failure)
            {
                WriteError(id, "FAILED", failure.Message);
            }
        }

        // ---- config ---------------------------------------------------------------------

        private static bool TryParseColor(string token, out Color color)
        {
            color = currentColor;
            if (string.IsNullOrEmpty(token)) return false;
            string t = token.Trim().ToLowerInvariant();
            switch (t)
            {
                case "blue": color = Color.FromRgb(59, 130, 246); return true;
                case "pink": color = Color.FromRgb(236, 72, 153); return true;
                case "purple": color = Color.FromRgb(168, 85, 247); return true;
                case "mint": color = Color.FromRgb(16, 185, 129); return true;
                case "amber": color = Color.FromRgb(245, 158, 11); return true;
                case "cyan": color = Color.FromRgb(6, 182, 212); return true;
                case "red": color = Color.FromRgb(239, 68, 68); return true;
            }
            if (t.StartsWith("#") && t.Length == 7)
            {
                byte r, g, b;
                if (byte.TryParse(t.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                    && byte.TryParse(t.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                    && byte.TryParse(t.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                {
                    color = Color.FromRgb(r, g, b);
                    return true;
                }
            }
            return false;
        }

        private static void HandleConfig(long id, Dictionary<string, object> message)
        {
            string colorText = ToText(message, "color");
            Color parsed;
            if (TryParseColor(colorText, out parsed)) currentColor = parsed;

            double ds = ToDouble(message, "dotSize", double.NaN);
            if (!double.IsNaN(ds)) currentDotSize = Math.Max(8.0, Math.Min(28.0, ds));

            if (message.ContainsKey("showRing")) currentShowRing = ToBool(message, "showRing", currentShowRing);
            if (message.ContainsKey("showBadge")) currentShowBadge = ToBool(message, "showBadge", currentShowBadge);
            if (message.ContainsKey("showBorder"))
            {
                borderEnabled = ToBool(message, "showBorder", borderEnabled);
                if (!borderEnabled) ClearBorder();
            }

            pointer.ApplyConfig(currentColor, currentDotSize, currentShowRing, currentShowBadge);
            if (border != null) border.ApplyColor(currentColor);
            if (previewLayer != null) previewLayer.ApplyColor(currentColor);

            Reply(id, new Dictionary<string, object>
            {
                { "configured", true },
                { "color", string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", currentColor.R, currentColor.G, currentColor.B) },
                { "dotSize", currentDotSize },
                { "showRing", currentShowRing },
                { "showBorder", borderEnabled },
                { "showBadge", currentShowBadge }
            });
        }

        // ---- pointer --------------------------------------------------------------------

        private static void HandlePointer(long id, Dictionary<string, object> message)
        {
            double targetX = ToDouble(message, "x", double.NaN);
            double targetY = ToDouble(message, "y", double.NaN);
            if (double.IsNaN(targetX) || double.IsNaN(targetY)) { WriteError(id, "BAD_REQUEST", "pointer needs x and y"); return; }

            // A window handle turns x/y into window-local coordinates, the space desktop_act already speaks;
            // without one, x/y are physical screen pixels, the space SendInput speaks.
            long windowHandle = ToLong(message, "hwnd", 0);
            bool relative = ToBool(message, "relative", false);
            if (windowHandle != 0)
            {
                double screenX, screenY;
                if (!Native.TryScreenPoint(new IntPtr(windowHandle), targetX, targetY, relative, out screenX, out screenY))
                {
                    WriteError(id, "WINDOW_CHANGED", "window bounds unavailable for hwnd " + windowHandle);
                    return;
                }
                targetX = screenX;
                targetY = screenY;
            }

            string gestureText = ToText(message, "gesture");
            Gesture gesture = Gesture.Move;
            if (gestureText != null)
            {
                if (string.Equals(gestureText, "click", StringComparison.OrdinalIgnoreCase)) gesture = Gesture.Click;
                else if (string.Equals(gestureText, "drag", StringComparison.OrdinalIgnoreCase)) gesture = Gesture.Drag;
                else if (string.Equals(gestureText, "move", StringComparison.OrdinalIgnoreCase)) gesture = Gesture.Move;
                else { WriteError(id, "BAD_REQUEST", "unknown gesture: " + gestureText); return; }
            }

            double durationMs = ToDouble(message, "durationMs", double.NaN);
            bool awaitDispatch = ToBool(message, "awaitDispatch", false);
            string label = ToText(message, "label");
            bool hasLabel = currentShowBadge && !string.IsNullOrEmpty(label);

            double fromX = hasPosition ? lastX : targetX;
            double fromY = hasPosition ? lastY : targetY;
            double toX = targetX;
            double toY = targetY;

            if (gesture == Gesture.Drag)
            {
                fromX = targetX;
                fromY = targetY;
                toX = ToDouble(message, "toX", targetX);
                toY = ToDouble(message, "toY", targetY);
                if (windowHandle != 0)
                {
                    double screenX, screenY;
                    if (Native.TryScreenPoint(new IntPtr(windowHandle), toX, toY, relative, out screenX, out screenY))
                    {
                        toX = screenX;
                        toY = screenY;
                    }
                }
            }

            StartFadeCancel();
            pointerIdle.Stop();
            pointerIdle.Start();

            // Smart Occlusion Yield: when target sits behind the user's active window and PiP stage is visible for it,
            // render ONLY inside the PiP mini-dot so the user's foreground workspace stays 100% clean & undisturbed!
            IntPtr targetWinPtr = windowHandle != 0 ? new IntPtr(windowHandle) : IntPtr.Zero;
            pointerActive = true;
            pointerTargetHwnd = targetWinPtr;
            pointerLastLabel = hasLabel ? label : null;
            pointerHasLocalOffset = false;
            if (targetWinPtr != IntPtr.Zero)
            {
                Native.RECT targetRect;
                if (Native.TryBounds(targetWinPtr, out targetRect))
                {
                    pointerHasLocalOffset = true;
                    pointerLocalX = toX - targetRect.Left;
                    pointerLocalY = toY - targetRect.Top;
                }
                pointerWatch.Start();
            }
            else
            {
                pointerWatch.Stop();
            }

            bool yieldToPip = targetWinPtr != IntPtr.Zero
                && previewLayer != null
                && previewLayer.IsStageVisible
                && previewLayer.SourceHwnd == targetWinPtr
                && Native.IsPointOccluded(targetWinPtr, toX, toY);
            if (yieldToPip)
            {
                pointerGliding = false;
                pointerGlideGen++;
                if (pointerVisible)
                {
                    pointerVisible = false;
                    pointer.StopBreathing();
                    pointerLayer.Hide();
                }
                if (borderLayer != null && borderVisible)
                {
                    borderVisible = false;
                    borderLayer.Hide();
                }
                hasPosition = true;
                lastX = toX;
                lastY = toY;
                previewLayer.MirrorPointer(targetWinPtr, toX, toY, gesture == Gesture.Click);
                if (awaitDispatch) Reply(id, new Dictionary<string, object> { { "arrived", true }, { "x", toX }, { "y", toY }, { "occludedToPip", true } });
                else Reply(id, new Dictionary<string, object> { { "accepted", true }, { "travelMs", 0 }, { "occludedToPip", true } });
                return;
            }

            int virtualLeft = Native.VirtualLeft, virtualTop = Native.VirtualTop;
            int virtualRight = virtualLeft + Native.VirtualWidth, virtualBottom = virtualTop + Native.VirtualHeight;
            bool placeLabelLeft = hasLabel && (toX + BadgeHeadroomRight > virtualRight);

            int padLeft = placeLabelLeft ? BadgeHeadroomRight : Margin;
            int padRight = (hasLabel && !placeLabelLeft) ? BadgeHeadroomRight : Margin;
            int padBottom = hasLabel ? BadgeHeadroomBottom : Margin;

            int left = (int)Math.Floor(Math.Min(fromX, toX)) - padLeft;
            int top = (int)Math.Floor(Math.Min(fromY, toY)) - Margin;
            int right = (int)Math.Ceiling(Math.Max(fromX, toX)) + padRight;
            int bottom = (int)Math.Ceiling(Math.Max(fromY, toY)) + padBottom;

            if (left < virtualLeft) left = virtualLeft;
            if (top < virtualTop) top = virtualTop;
            if (right > virtualRight) right = virtualRight;
            if (bottom > virtualBottom) bottom = virtualBottom;
            if (right - left < 2) right = left + 2;
            if (bottom - top < 2) bottom = top + 2;

            pointerLayer.Place(left, top, right - left, bottom - top);
            pointerVisible = true;
            double scale = pointerLayer.Scale;
            if (scale <= 0) scale = 1.0;

            double localFromX = (fromX - left) / scale;
            double localFromY = (fromY - top) / scale;
            double localToX = (toX - left) / scale;
            double localToY = (toY - top) / scale;

            pointer.SetLabel(hasLabel ? label : null, placeLabelLeft);
            pointer.SnapTo(localFromX, localFromY);
            hasPosition = true;
            lastX = toX;
            lastY = toY;

            double travelMs = durationMs;
            if (double.IsNaN(travelMs) || travelMs < 0)
            {
                double distance = Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY));
                travelMs = Math.Max(260.0, Math.Min(700.0, distance * 0.55));
            }
            if (travelMs > 4000) travelMs = 4000;

            int glideGen = ++pointerGlideGen;
            pointerGliding = true;
            pointer.StartBreathing();
            if (previewLayer != null && previewLayer.IsStageVisible)
            {
                previewLayer.MirrorPointer(windowHandle != 0 ? new IntPtr(windowHandle) : IntPtr.Zero, fromX, fromY, false);
            }
            Action arrived = delegate
            {
                if (glideGen == pointerGlideGen) pointerGliding = false;
                if (gesture == Gesture.Drag) pointer.TracePath(new Point(localFromX, localFromY), new Point(localToX, localToY));
                if (gesture == Gesture.Click) pointer.ShowPress();
                if (previewLayer != null && previewLayer.IsStageVisible)
                {
                    previewLayer.MirrorPointer(windowHandle != 0 ? new IntPtr(windowHandle) : IntPtr.Zero, toX, toY, gesture == Gesture.Click);
                }
                if (awaitDispatch) Reply(id, new Dictionary<string, object> { { "arrived", true }, { "x", toX }, { "y", toY } });
            };

            pointer.GlideTo(localToX, localToY, travelMs, arrived);
            if (!awaitDispatch)
            {
                Reply(id, new Dictionary<string, object> { { "accepted", true }, { "travelMs", travelMs } });
            }
        }

        private static void PlacePointerStatic(double screenX, double screenY, string label)
        {
            pointerFadeGen++;
            pointer.Restore();

            bool hasLabel = currentShowBadge && !string.IsNullOrEmpty(label);
            int virtualLeft = Native.VirtualLeft, virtualTop = Native.VirtualTop;
            int virtualRight = virtualLeft + Native.VirtualWidth, virtualBottom = virtualTop + Native.VirtualHeight;
            bool placeLabelLeft = hasLabel && (screenX + BadgeHeadroomRight > virtualRight);

            int padLeft = placeLabelLeft ? BadgeHeadroomRight : Margin;
            int padRight = (hasLabel && !placeLabelLeft) ? BadgeHeadroomRight : Margin;
            int padBottom = hasLabel ? BadgeHeadroomBottom : Margin;

            int left = (int)Math.Floor(screenX) - padLeft;
            int top = (int)Math.Floor(screenY) - Margin;
            int right = (int)Math.Ceiling(screenX) + padRight;
            int bottom = (int)Math.Ceiling(screenY) + padBottom;

            if (left < virtualLeft) left = virtualLeft;
            if (top < virtualTop) top = virtualTop;
            if (right > virtualRight) right = virtualRight;
            if (bottom > virtualBottom) bottom = virtualBottom;
            if (right - left < 2) right = left + 2;
            if (bottom - top < 2) bottom = top + 2;

            pointerLayer.Place(left, top, right - left, bottom - top);
            pointerVisible = true;
            double scale = pointerLayer.Scale;
            if (scale <= 0) scale = 1.0;

            double localX = (screenX - left) / scale;
            double localY = (screenY - top) / scale;

            pointer.SetLabel(hasLabel ? label : null, placeLabelLeft);
            pointer.SnapTo(localX, localY);
            pointer.StartBreathing();
        }

        private static void OnPointerWatch(object sender, EventArgs e)
        {
            try
            {
                if (!pointerActive || pointerTargetHwnd == IntPtr.Zero)
                {
                    pointerWatch.Stop();
                    return;
                }
                if (!Native.IsWindow(pointerTargetHwnd))
                {
                    pointerActive = false;
                    pointerGliding = false;
                    pointerTargetHwnd = IntPtr.Zero;
                    pointerWatch.Stop();
                    if (pointerVisible)
                    {
                        pointerVisible = false;
                        pointer.StopBreathing();
                        pointerLayer.Hide();
                    }
                    return;
                }
                Native.RECT bounds;
                if (!Native.TryBounds(pointerTargetHwnd, out bounds))
                {
                    if (pointerVisible)
                    {
                        pointerVisible = false;
                        pointerGliding = false;
                        pointerGlideGen++;
                        pointer.StopBreathing();
                        pointerLayer.Hide();
                    }
                    return;
                }

                double curX = pointerHasLocalOffset ? (bounds.Left + pointerLocalX) : lastX;
                double curY = pointerHasLocalOffset ? (bounds.Top + pointerLocalY) : lastY;
                bool moved = Math.Abs(curX - lastX) >= 1.0 || Math.Abs(curY - lastY) >= 1.0;
                lastX = curX;
                lastY = curY;

                bool shouldYield = previewLayer != null
                    && previewLayer.IsStageVisible
                    && previewLayer.SourceHwnd == pointerTargetHwnd
                    && Native.IsPointOccluded(pointerTargetHwnd, curX, curY);
                if (shouldYield)
                {
                    if (pointerVisible)
                    {
                        pointerVisible = false;
                        pointerGliding = false;
                        pointerGlideGen++;
                        pointer.StopBreathing();
                        pointerLayer.Hide();
                        previewLayer.MirrorPointer(pointerTargetHwnd, curX, curY, false);
                    }
                    return;
                }

                if (!pointerVisible)
                {
                    pointerGliding = false;
                    pointerGlideGen++;
                    PlacePointerStatic(curX, curY, pointerLastLabel);
                }
                else if (moved && !pointerGliding)
                {
                    PlacePointerStatic(curX, curY, pointerLastLabel);
                }
            }
            catch (Exception) { pointerWatch.Stop(); }
        }

        // ---- border ---------------------------------------------------------------------

        private static void HandleBorder(long id, Dictionary<string, object> message)
        {
            long hwnd = ToLong(message, "hwnd", 0);
            if (hwnd == 0)
            {
                ClearBorder();
                Reply(id, new Dictionary<string, object> { { "cleared", true } });
                return;
            }

            if (borderLayer == null || !borderEnabled)
            {
                Reply(id, new Dictionary<string, object> { { "skipped", true }, { "reason", "border disabled" } });
                return;
            }

            StartFadeCancel();
            borderTarget = new IntPtr(hwnd);
            borderIdle.Stop();
            borderIdle.Start();

            bool shown = PlaceBorder();
            if (shown && !borderShownOnce) { borderShownOnce = true; border.Arrive(); }
            borderWatch.Start();
            Reply(id, new Dictionary<string, object> { { "tracking", shown }, { "hwnd", hwnd } });
        }

        private static bool PlaceBorder()
        {
            if (borderLayer == null || borderTarget == IntPtr.Zero) return false;
            Native.RECT bounds;
            if (!Native.TryBounds(borderTarget, out bounds))
            {
                if (borderVisible) { borderLayer.Hide(); borderVisible = false; }
                return false;
            }
            int width = bounds.Right - bounds.Left;
            int height = bounds.Bottom - bounds.Top;
            if (width < 8 || height < 8) return false;
            if (previewLayer != null && previewLayer.IsStageVisible && previewLayer.SourceHwnd == borderTarget
                && Native.IsPointOccluded(borderTarget, bounds.Left + width / 2.0, bounds.Top + height / 2.0))
            {
                if (borderVisible) { borderLayer.Hide(); borderVisible = false; }
                return false;
            }
            borderLayer.Place(bounds.Left, bounds.Top, width, height);
            double scale = borderLayer.Scale;
            if (scale <= 0) scale = 1.0;
            border.Fit(width / scale, height / scale, 8.0);
            borderVisible = true;
            return true;
        }

        private static void OnBorderWatch(object sender, EventArgs e)
        {
            try
            {
                if (borderTarget == IntPtr.Zero || borderLayer == null) { borderWatch.Stop(); return; }
                PlaceBorder();
            }
            catch (Exception) { borderWatch.Stop(); }
        }

        private static void ClearBorder()
        {
            borderWatch.Stop();
            borderTarget = IntPtr.Zero;
            borderIdle.Stop();
            if (borderLayer != null && borderVisible)
            {
                borderVisible = false;
                int gen = ++borderFadeGen;
                border.FadeOut(TimeSpan.FromMilliseconds(FadeMs));
                ScheduleHide(borderLayer, new Func<bool>(delegate { return !borderVisible && gen == borderFadeGen; }));
            }
        }

        // ---- preview (DWM PiP) ----------------------------------------------------------

        private static void EmitPreviewState(Dictionary<string, object> state)
        {
            if (shuttingDown || state == null) return;
            state["event"] = "preview_state";
            WriteLine(Json.Serialize(state));
        }

        private static PreviewWindow EnsurePreviewLayer()
        {
            if (previewLayer == null && !shuttingDown)
            {
                previewLayer = new PreviewWindow(dispatcher, excludeFromCapture, EmitPreviewState);
                previewLayer.ApplyColor(currentColor);
            }
            return previewLayer;
        }

        private static void HandlePreview(long id, Dictionary<string, object> message)
        {
            long hwndVal = ToLong(message, "hwnd", 0);
            if (hwndVal == 0)
            {
                if (previewLayer != null) previewLayer.Clear();
                Reply(id, new Dictionary<string, object> { { "cleared", true } });
                return;
            }
            var layer = EnsurePreviewLayer();
            if (layer == null)
            {
                Reply(id, new Dictionary<string, object> { { "hr", -1 }, { "drew", false } });
                return;
            }
            int? reqX = message.ContainsKey("x") && message["x"] != null ? (int?)Convert.ToInt32(ToDouble(message, "x", 0)) : null;
            int? reqY = message.ContainsKey("y") && message["y"] != null ? (int?)Convert.ToInt32(ToDouble(message, "y", 0)) : null;
            int? reqW = message.ContainsKey("w") && message["w"] != null ? (int?)Convert.ToInt32(ToDouble(message, "w", 0)) : null;
            int? reqH = message.ContainsKey("h") && message["h"] != null ? (int?)Convert.ToInt32(ToDouble(message, "h", 0)) : null;
            int opVal = (int)Math.Max(1, Math.Min(255, ToLong(message, "opacity", 255)));
            bool force = ToBool(message, "force", false);
            bool? smartHide = message.ContainsKey("smartHide") && message["smartHide"] != null ? (bool?)ToBool(message, "smartHide", true) : null;
            bool? collapsed = message.ContainsKey("collapsed") && message["collapsed"] != null ? (bool?)ToBool(message, "collapsed", false) : null;
            bool resetPosition = ToBool(message, "resetPosition", false);

            var res = layer.ShowPreview(new IntPtr(hwndVal), reqX, reqY, reqW, reqH, (byte)opVal, force, smartHide, collapsed, resetPosition);
            Reply(id, res);
        }

        private static void HandlePreviewClear(long id)
        {
            if (previewLayer != null) previewLayer.Clear();
            Reply(id, new Dictionary<string, object> { { "cleared", true } });
        }

        // ---- settling -------------------------------------------------------------------

        private static void HandleSettle(long id, Dictionary<string, object> message)
        {
            double afterMs = ToDouble(message, "afterMs", 0);
            if (afterMs > 0)
            {
                settleDelay.Stop();
                settleDelay.Interval = TimeSpan.FromMilliseconds(Math.Min(afterMs, 600000.0));
                settleDelay.Start();
                Reply(id, new Dictionary<string, object> { { "settled", true }, { "afterMs", afterMs } });
                return;
            }
            settleDelay.Stop();
            Clear(false);
            Reply(id, new Dictionary<string, object> { { "settled", true } });
        }

        private static void OnSettleDelay(object sender, EventArgs e)
        {
            settleDelay.Stop();
            Clear(false);
        }

        private static void OnPointerIdle(object sender, EventArgs e)
        {
            pointerIdle.Stop();
            pointerWatch.Stop();
            pointerActive = false;
            pointerGliding = false;
            pointerGlideGen++;
            pointerTargetHwnd = IntPtr.Zero;
            if (previewLayer != null) previewLayer.HideMiniDot();
            if (!pointerVisible) return;
            pointerVisible = false;
            int gen = ++pointerFadeGen;
            pointer.StopBreathing();
            pointer.FadeOut(TimeSpan.FromMilliseconds(FadeMs));
            ScheduleHide(pointerLayer, new Func<bool>(delegate { return !pointerVisible && gen == pointerFadeGen; }));
        }

        private static void OnBorderIdle(object sender, EventArgs e)
        {
            borderIdle.Stop();
            if (borderTarget == IntPtr.Zero) return;
            ClearBorder();
        }

        private static void Clear(bool includePreview)
        {
            pointerIdle.Stop();
            pointerWatch.Stop();
            pointerActive = false;
            pointerGliding = false;
            pointerGlideGen++;
            pointerTargetHwnd = IntPtr.Zero;
            borderIdle.Stop();
            borderWatch.Stop();
            borderTarget = IntPtr.Zero;

            if (previewLayer != null)
            {
                if (includePreview) previewLayer.Clear();
                else previewLayer.HideMiniDot();
            }

            if (pointerVisible)
            {
                pointerVisible = false;
                int gen = ++pointerFadeGen;
                pointer.StopBreathing();
                pointer.FadeOut(TimeSpan.FromMilliseconds(FadeMs));
                ScheduleHide(pointerLayer, new Func<bool>(delegate { return !pointerVisible && gen == pointerFadeGen; }));
            }
            if (borderVisible)
            {
                borderVisible = false;
                borderShownOnce = false;
                int gen = ++borderFadeGen;
                border.FadeOut(TimeSpan.FromMilliseconds(FadeMs));
                ScheduleHide(borderLayer, new Func<bool>(delegate { return !borderVisible && gen == borderFadeGen; }));
            }
        }

        /// <summary>Hide a window once its fade has run, unless something brought it back meanwhile.</summary>
        private static void ScheduleHide(OverlayWindow layer, Func<bool> stillHidden)
        {
            if (layer == null) return;
            var timer = NewTimer(FadeMs + 120, null);
            timer.Tick += delegate
            {
                timer.Stop();
                if (stillHidden()) layer.Hide();
            };
            timer.Start();
        }

        /// <summary>Undo any fade or pending delayed settle, so a new instruction never lands on a half-erased overlay.</summary>
        private static void StartFadeCancel()
        {
            if (settleDelay != null) settleDelay.Stop();
            pointerFadeGen++;
            borderFadeGen++;
            pointer.StopBreathing();
            pointer.Restore();
            if (border != null) border.Steady();
        }

        // ---- shutdown -------------------------------------------------------------------

        private static void Shutdown(int code)
        {
            if (shuttingDown) return;
            shuttingDown = true;
            try { if (settleDelay != null) settleDelay.Stop(); } catch (Exception) { }
            try { if (borderWatch != null) borderWatch.Stop(); } catch (Exception) { }
            try { if (pointerWatch != null) pointerWatch.Stop(); } catch (Exception) { }
            try { if (pointerIdle != null) pointerIdle.Stop(); } catch (Exception) { }
            try { if (borderIdle != null) borderIdle.Stop(); } catch (Exception) { }
            try { if (pointerLayer != null) pointerLayer.Dispose(); } catch (Exception) { }
            try { if (borderLayer != null) borderLayer.Dispose(); } catch (Exception) { }
            try { if (previewLayer != null) previewLayer.Dispose(); } catch (Exception) { }
            try { dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Application.Current.Shutdown(code); })); }
            catch (Exception) { }
        }

        // ---- plumbing -------------------------------------------------------------------

        private static void Reply(long id, Dictionary<string, object> result)
        {
            var payload = new Dictionary<string, object>();
            payload["id"] = id;
            payload["ok"] = true;
            payload["result"] = result;
            WriteLine(Json.Serialize(payload));
        }

        private static void WriteError(long id, string code, string message)
        {
            var error = new Dictionary<string, object>();
            error["code"] = code;
            error["message"] = message;
            var payload = new Dictionary<string, object>();
            payload["id"] = id;
            payload["ok"] = false;
            payload["error"] = error;
            WriteLine(Json.Serialize(payload));
        }

        private static void WriteLine(string line)
        {
            lock (WriteLock)
            {
                try
                {
                    if (utf8Out != null) utf8Out.WriteLine(line);
                    else { Console.Out.WriteLine(line); Console.Out.Flush(); }
                }
                catch (Exception) { }
            }
        }

        private static string ToText(Dictionary<string, object> message, string key)
        {
            object value;
            if (!message.TryGetValue(key, out value) || value == null) return null;
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static double ToDouble(Dictionary<string, object> message, string key, double fallback)
        {
            object value;
            if (!message.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }

        private static long ToLong(Dictionary<string, object> message, string key, long fallback)
        {
            object value;
            if (!message.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }

        private static bool ToBool(Dictionary<string, object> message, string key, bool fallback)
        {
            object value;
            if (!message.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }
    }
}