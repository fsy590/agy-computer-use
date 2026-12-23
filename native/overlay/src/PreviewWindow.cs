// PreviewWindow.cs — GPU-composited Picture-in-Picture live window preview via DwmRegisterThumbnail,
// with a click-through sibling mini-pointer layer that mirrors pointer gestures inside the thumbnail.
//
// Constraints enforced:
// - WS_POPUP + WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW (never steals focus, never enters Alt+Tab).
// - WDA_EXCLUDEFROMCAPTURE so desktop_observe(mode="screenshot") never captures the PiP card.
// - Per-pixel alpha with an OPAQUE dark card backdrop (never SetLayeredWindowAttributes global alpha).
// - Register DWM thumbnail before showing; always unregister old handle on switch, clear, or dispose.
// - Draggable header bar without activating the window, plus a close button and auto-watch for source close/minimize.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace AgyCua.Overlay
{
    internal sealed class PreviewWindow : IDisposable
    {
        private const int SW_HIDE = 0;
        private const int WM_DPICHANGED = 0x02E0;
        private const int DefaultWidthPx = 520;
        private const int DefaultHeightPx = 340;
        private const int DefaultMarginPx = 28;
        private const int EdgeGapPx = 16;
        private const int SnapThresholdPx = 28;
        private const double HeaderHeightDip = 30.0;
        private const double FramePadDip = 6.0;

        private static readonly int[] PresetWidths = new int[] { 360, 520, 720 };
        private static readonly int[] PresetHeights = new int[] { 240, 340, 470 };
        private static readonly string[] PresetLabels = new string[] { "S", "M", "L" };

        private readonly Dispatcher dispatcher;
        private readonly HwndSource source;
        private readonly HwndSource headerSource;
        private readonly bool excludeFromCapture;
        private readonly Action<Dictionary<string, object>> onStateChanged;
        private readonly Border cardBorder;
        private readonly Border headerBar;
        private readonly Ellipse liveDot;
        private readonly TextBlock titleText;
        private readonly Border sizeBtn;
        private readonly TextBlock sizeText;
        private readonly Border bgModeBtn;
        private readonly TextBlock bgModeText;
        private readonly Border closeBtn;

        // Click-through sibling overlay sitting directly over the DWM thumbnail rect to draw the mini-dot above DWM.
        private readonly OverlayWindow miniDotLayer;
        private readonly Ellipse miniGlow;
        private readonly Ellipse miniCore;
        private readonly Ellipse miniRipple;
        private readonly ScaleTransform miniRippleScale;

        private readonly DispatcherTimer watchTimer;

        private IntPtr thumbHandle = IntPtr.Zero;
        private IntPtr sourceHwnd = IntPtr.Zero;
        private IntPtr suspendedHwnd = IntPtr.Zero;
        private bool visible;
        private bool hiddenForForeground;
        private bool smartHide = true;
        private bool collapsed;
        private bool disposed;
        private bool userClosed;
        private bool lastSourceMinimized;

        private int winX, winY, winW = DefaultWidthPx, winH = DefaultHeightPx;
        private int shownWinX, shownWinY, shownWinW, shownWinH;
        private double shownScale;
        private bool hasCustomPosition;
        private int destLeftPx, destTopPx, destRightPx, destBottomPx;
        private int lastSrcW, lastSrcH;
        private byte currentOpacity = 255;
        private int watchTickCount;
        private Dictionary<string, object> lastResult;

        private bool dragging;
        private bool dragMoved;
        private Native.POINT dragStartCursor;
        private int dragStartWinX, dragStartWinY;
        private long lastHeaderClickMs;
        private double lastHeaderClickX, lastHeaderClickY;

        private Color accentColor = Color.FromRgb(59, 130, 246);

        internal PreviewWindow(Dispatcher dispatcher, bool excludeFromCapture, Action<Dictionary<string, object>> onStateChanged = null)
        {
            this.dispatcher = dispatcher;
            this.excludeFromCapture = excludeFromCapture;
            this.onStateChanged = onStateChanged;

            var parameters = new HwndSourceParameters("agy-cua preview")
            {
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT:
                // Full kernel-level cross-process click-through on the thumbnail stage (both user & SendInput).
                ExtendedWindowStyle = 0x08000000 | 0x80 | 0x20,
                UsesPerPixelOpacity = true,
                Width = 1,
                Height = 1,
            };
            source = new HwndSource(parameters);
            source.AddHook(StageMessages);

            // Dedicated 30-DIP top header window WITHOUT WS_EX_TRANSPARENT so ONLY the header bar is draggable/closable
            var headerParams = new HwndSourceParameters("agy-cua preview-header")
            {
                WindowClassStyle = 0x0008,               // CS_DBLCLKS
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                ExtendedWindowStyle = 0x08000000 | 0x80,  // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                UsesPerPixelOpacity = true,
                Width = 1,
                Height = 1,
            };
            headerSource = new HwndSource(headerParams);
            headerSource.AddHook(HeaderMessages);

            headerBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(22, 27, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(215, accentColor.R, accentColor.G, accentColor.B)),
                BorderThickness = new Thickness(1.5, 1.5, 1.5, 0),
                CornerRadius = new CornerRadius(11, 11, 0, 0),
                Padding = new Thickness(10, 0, 6, 0),
                Cursor = Cursors.SizeAll,
            };

            var headerDock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };

            closeBtn = new Border
            {
                Width = 22,
                Height = 20,
                CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "\u00D7",
                    Foreground = new SolidColorBrush(Color.FromRgb(180, 192, 212)),
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0),
                },
            };
            DockPanel.SetDock(closeBtn, Dock.Right);
            closeBtn.MouseEnter += delegate { closeBtn.Background = new SolidColorBrush(Color.FromArgb(70, 239, 68, 68)); };
            closeBtn.MouseLeave += delegate { closeBtn.Background = Brushes.Transparent; };
            closeBtn.MouseLeftButtonDown += OnCloseClick;

            bgModeText = new TextBlock
            {
                Text = "置底",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            bgModeBtn = new Border
            {
                Width = 38,
                Height = 19,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(35, 148, 163, 184)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(75, 148, 163, 184)),
                BorderThickness = new Thickness(0.8),
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Child = bgModeText,
            };
            DockPanel.SetDock(bgModeBtn, Dock.Right);
            bgModeBtn.MouseEnter += delegate
            {
                bgModeBtn.Background = lastSourceMinimized
                    ? new SolidColorBrush(Color.FromArgb(95, 245, 158, 11))
                    : new SolidColorBrush(Color.FromArgb(75, accentColor.R, accentColor.G, accentColor.B));
            };
            bgModeBtn.MouseLeave += delegate { RefreshBgModeButtonVisual(); };
            bgModeBtn.MouseLeftButtonDown += OnBgModeClick;

            sizeText = new TextBlock
            {
                Text = "M",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sizeBtn = new Border
            {
                Width = 22,
                Height = 19,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(35, 148, 163, 184)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(75, 148, 163, 184)),
                BorderThickness = new Thickness(0.8),
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Child = sizeText,
            };
            DockPanel.SetDock(sizeBtn, Dock.Right);
            sizeBtn.MouseEnter += delegate
            {
                sizeBtn.Background = new SolidColorBrush(Color.FromArgb(75, accentColor.R, accentColor.G, accentColor.B));
            };
            sizeBtn.MouseLeave += delegate
            {
                sizeBtn.Background = new SolidColorBrush(Color.FromArgb(35, 148, 163, 184));
            };
            sizeBtn.MouseLeftButtonDown += OnSizeClick;

            liveDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(accentColor),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(liveDot, Dock.Left);

            titleText = new TextBlock
            {
                Text = "实时预览",
                Foreground = new SolidColorBrush(Color.FromRgb(235, 241, 250)),
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };

            headerDock.Children.Add(closeBtn);
            headerDock.Children.Add(bgModeBtn);
            headerDock.Children.Add(sizeBtn);
            headerDock.Children.Add(liveDot);
            headerDock.Children.Add(titleText);
            headerBar.Child = headerDock;

            headerBar.MouseLeftButtonDown += OnHeaderMouseDown;
            headerBar.MouseMove += OnHeaderMouseMove;
            headerBar.MouseLeftButtonUp += OnHeaderMouseUp;

            // Opaque dark stage card backing so nothing bleeds through behind letterboxed DWM thumbnail
            cardBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(13, 17, 23)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(215, accentColor.R, accentColor.G, accentColor.B)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(11),
            };

            source.RootVisual = cardBorder;
            headerSource.RootVisual = headerBar;
            Native.ShowWindow(source.Handle, SW_HIDE);
            Native.ShowWindow(headerSource.Handle, SW_HIDE);
            if (excludeFromCapture)
            {
                try { Native.SetWindowDisplayAffinity(source.Handle, Native.WDA_EXCLUDEFROMCAPTURE); }
                catch (Exception) { }
                try { Native.SetWindowDisplayAffinity(headerSource.Handle, Native.WDA_EXCLUDEFROMCAPTURE); }
                catch (Exception) { }
            }

            // Sibling click-through mini-dot layer that floats above the DWM thumbnail
            miniDotLayer = new OverlayWindow("agy-cua preview-dot", excludeFromCapture);
            miniRippleScale = new ScaleTransform(1.0, 1.0);
            miniRipple = new Ellipse
            {
                Width = 18,
                Height = 18,
                Stroke = new SolidColorBrush(accentColor),
                StrokeThickness = 1.6,
                Fill = Brushes.Transparent,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = miniRippleScale,
            };
            miniGlow = new Ellipse
            {
                Width = 16,
                Height = 16,
                Fill = new SolidColorBrush(Color.FromArgb(115, accentColor.R, accentColor.G, accentColor.B)),
                Opacity = 0,
                Effect = new BlurEffect { Radius = 5 },
            };
            miniCore = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(accentColor),
                Stroke = Brushes.White,
                StrokeThickness = 1.3,
                Opacity = 0,
            };
            miniDotLayer.Root.Children.Add(miniRipple);
            miniDotLayer.Root.Children.Add(miniGlow);
            miniDotLayer.Root.Children.Add(miniCore);
            miniDotLayer.Hide();

            watchTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            watchTimer.Interval = TimeSpan.FromMilliseconds(250);
            watchTimer.Tick += OnWatchTick;
        }

        internal IntPtr SourceHwnd { get { return sourceHwnd; } }
        internal bool IsVisible { get { return visible; } }
        internal bool IsStageVisible { get { return visible && !collapsed && !hiddenForForeground; } }

        private int HeaderHeightPx
        {
            get
            {
                double s = Scale;
                if (s <= 0) s = 1.0;
                return Math.Max(16, (int)Math.Ceiling(HeaderHeightDip * s));
            }
        }

        private int CurrentPresetIndex()
        {
            if (winW <= 440) return 0; // S
            if (winW <= 620) return 1; // M
            return 2;                  // L
        }

        private void RefreshSizeButtonLabel()
        {
            sizeText.Text = PresetLabels[CurrentPresetIndex()];
        }

        private void ApplyHeaderCollapsedChrome()
        {
            if (collapsed)
            {
                headerBar.CornerRadius = new CornerRadius(11);
                headerBar.BorderThickness = new Thickness(1.5);
            }
            else
            {
                headerBar.CornerRadius = new CornerRadius(11, 11, 0, 0);
                headerBar.BorderThickness = new Thickness(1.5, 1.5, 1.5, 0);
            }
        }

        private void EmitState(string reason, string presetLabel, bool? previewEnabled = null)
        {
            if (onStateChanged == null || disposed) return;
            try
            {
                var payload = new Dictionary<string, object>
                {
                    { "reason", reason },
                    { "x", winX },
                    { "y", winY },
                    { "w", winW },
                    { "h", winH },
                    { "visibleH", collapsed ? HeaderHeightPx : winH },
                    { "collapsed", collapsed },
                    { "smartHide", smartHide },
                    { "preset", presetLabel ?? PresetLabels[CurrentPresetIndex()] }
                };
                if (previewEnabled.HasValue) payload["preview"] = previewEnabled.Value;
                onStateChanged(payload);
            }
            catch (Exception) { }
        }

        private static void ClampPositionToWorkArea(ref int x, ref int y, int w, int h)
        {
            Native.RECT work;
            if (!Native.TryMonitorWorkAreaFromPoint(x + w / 2, y + h / 2, out work)) return;
            int minX = work.Left + 8;
            int maxX = Math.Max(minX, work.Right - w - 8);
            int minY = work.Top + 8;
            int maxY = Math.Max(minY, work.Bottom - h - 8);
            if (x < minX) x = minX;
            if (x > maxX) x = maxX;
            if (y < minY) y = minY;
            if (y > maxY) y = maxY;
        }

        private static void SnapAndClampPosition(ref int x, ref int y, int w, int h)
        {
            Native.RECT work;
            if (!Native.TryMonitorWorkAreaFromPoint(x + w / 2, y + h / 2, out work)) return;
            ClampPositionToWorkArea(ref x, ref y, w, h);
            int leftSnap = work.Left + EdgeGapPx;
            int rightSnap = Math.Max(leftSnap, work.Right - w - EdgeGapPx);
            int topSnap = work.Top + EdgeGapPx;
            int bottomSnap = Math.Max(topSnap, work.Bottom - h - EdgeGapPx);
            if (Math.Abs(x - leftSnap) <= SnapThresholdPx) x = leftSnap;
            else if (Math.Abs(x - rightSnap) <= SnapThresholdPx) x = rightSnap;
            if (Math.Abs(y - topSnap) <= SnapThresholdPx) y = topSnap;
            else if (Math.Abs(y - bottomSnap) <= SnapThresholdPx) y = bottomSnap;
        }

        internal void ApplyColor(Color color)
        {
            accentColor = color;
            var borderBrush = new SolidColorBrush(Color.FromArgb(215, color.R, color.G, color.B));
            cardBorder.BorderBrush = borderBrush;
            headerBar.BorderBrush = borderBrush;
            if (!lastSourceMinimized) liveDot.Fill = new SolidColorBrush(color);
            RefreshBgModeButtonVisual();
            miniCore.Fill = new SolidColorBrush(color);
            miniGlow.Fill = new SolidColorBrush(Color.FromArgb(115, color.R, color.G, color.B));
            miniRipple.Stroke = new SolidColorBrush(color);
        }

        private double Scale
        {
            get
            {
                try
                {
                    uint dpi = Native.GetDpiForWindow(source.Handle);
                    return dpi > 0 ? dpi / 96.0 : 1.0;
                }
                catch (Exception) { return 1.0; }
            }
        }

        private IntPtr StageMessages(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x84) { handled = true; return new IntPtr(-1); } // HTTRANSPARENT
            if (message == 0x21) { handled = true; return new IntPtr(3); }  // MA_NOACTIVATE
            if (message == WM_DPICHANGED) { dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(RefreshForDpiChange)); }
            return IntPtr.Zero;
        }

        private IntPtr HeaderMessages(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x21) { handled = true; return new IntPtr(3); }  // MA_NOACTIVATE
            if (message == WM_DPICHANGED) { dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(RefreshForDpiChange)); }
            return IntPtr.Zero;
        }

        private void RefreshForDpiChange()
        {
            if (disposed || !visible) return;
            double s = Scale;
            if (s <= 0) s = 1.0;
            if (Math.Abs(s - shownScale) < 0.001) return;
            shownScale = s;
            int headerPx = Math.Max(16, (int)Math.Ceiling(HeaderHeightDip * s));
            cardBorder.Width = winW / s;
            cardBorder.Height = winH / s;
            headerBar.Width = winW / s;
            headerBar.Height = headerPx / s;
            // Re-pin source card (when expanded) and header to cached physical geometry so WPF WM_DPICHANGED auto-resize cannot drift from dest.
            if (!collapsed)
            {
                Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, winX, winY, winW, winH,
                    Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            }
            Native.SetWindowPos(headerSource.Handle, Native.HWND_TOPMOST, winX, winY, winW, headerPx,
                Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            shownWinX = winX;
            shownWinY = winY;
            shownWinW = winW;
            shownWinH = collapsed ? headerPx : winH;
            if (!collapsed && thumbHandle != IntPtr.Zero)
            {
                int hr, w, h;
                UpdateThumbnailLayout(out hr, out w, out h);
            }
            if (!collapsed && miniCore.Opacity > 0)
            {
                int thumbW = destRightPx - destLeftPx;
                int thumbH = destBottomPx - destTopPx;
                if (thumbW >= 4 && thumbH >= 4)
                {
                    miniDotLayer.Place(winX + destLeftPx, winY + destTopPx, thumbW, thumbH);
                    Native.SetWindowPos(miniDotLayer.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                }
            }
            lastResult = null;
        }

        internal Dictionary<string, object> ShowPreview(
            IntPtr targetHwnd,
            int? reqX,
            int? reqY,
            int? reqW,
            int? reqH,
            byte opacity,
            bool force,
            bool? smartHideOpt = null,
            bool? collapsedOpt = null,
            bool resetPosition = false)
        {
            var result = new Dictionary<string, object>();
            if (disposed)
            {
                result["hr"] = -1;
                result["drew"] = false;
                return result;
            }

            if (force) userClosed = false;
            if (userClosed && !force)
            {
                result["hr"] = 0;
                result["drew"] = false;
                result["reason"] = "user-closed";
                result["userClosed"] = true;
                return result;
            }

            if (smartHideOpt.HasValue) smartHide = smartHideOpt.Value;
            if (resetPosition) hasCustomPosition = false;
            bool nextCollapsed = collapsedOpt.HasValue ? collapsedOpt.Value : collapsed;

            if (targetHwnd == IntPtr.Zero || !Native.TryPreviewable(targetHwnd))
            {
                bool canSuspend = targetHwnd != IntPtr.Zero && Native.IsWindow(targetHwnd);
                if (canSuspend)
                {
                    if (opacity != 0) currentOpacity = opacity;
                    if (reqW.HasValue) winW = Math.Max(160, Math.Min(1600, reqW.Value));
                    if (reqH.HasValue) winH = Math.Max(120, Math.Min(1000, reqH.Value));
                    if (reqX.HasValue && reqY.HasValue)
                    {
                        int cx = reqX.Value, cy = reqY.Value;
                        ClampPositionToWorkArea(ref cx, ref cy, winW, nextCollapsed ? HeaderHeightPx : winH);
                        winX = cx; winY = cy; hasCustomPosition = true;
                    }
                    collapsed = nextCollapsed;
                    SuspendForMinimize(targetHwnd);
                    result["suspended"] = true;
                }
                else
                {
                    Clear();
                    result["suspended"] = false;
                }
                result["hr"] = -2;
                result["drew"] = false;
                result["reason"] = "source window unavailable, hidden, or cloaked";
                return result;
            }

            bool isIconic = Native.IsIconic(targetHwnd);
            bool shouldHideForFg = smartHide && Native.IsRootForeground(targetHwnd);
            byte nextOpacity = opacity == 0 ? (byte)255 : opacity;
            int nextW = reqW.HasValue ? Math.Max(160, Math.Min(1600, reqW.Value)) : winW;
            int nextH = reqH.HasValue ? Math.Max(120, Math.Min(1000, reqH.Value)) : winH;
            int nextX = winX;
            int nextY = winY;
            bool explicitPos = reqX.HasValue && reqY.HasValue;
            if (explicitPos)
            {
                nextX = reqX.Value;
                nextY = reqY.Value;
                ClampPositionToWorkArea(ref nextX, ref nextY, nextW, nextCollapsed ? HeaderHeightPx : nextH);
            }
            else if (!hasCustomPosition)
            {
                int prevW = winW, prevH = winH;
                winW = nextW; winH = nextH;
                ComputeDefaultPosition(targetHwnd, out nextX, out nextY);
                winW = prevW; winH = prevH;
            }

            bool needRegister = (thumbHandle == IntPtr.Zero) || (sourceHwnd != targetHwnd);
            bool geomChanged = (nextX != winX) || (nextY != winY) || (nextW != winW) || (nextH != winH);
            bool opacityChanged = nextOpacity != currentOpacity;
            bool dpiChanged = Math.Abs(Scale - shownScale) >= 0.001;
            bool minStateChanged = isIconic != lastSourceMinimized;
            bool collapsedChanged = nextCollapsed != collapsed;
            bool fgHideChanged = shouldHideForFg != hiddenForForeground;
            bool activeNow = visible || hiddenForForeground;

            // Idempotent short-circuit: same window, same geometry, same opacity, DPI, minimize, collapsed & smartHide state -> never touch Z-order or DWM!
            if (!needRegister && activeNow && !geomChanged && !opacityChanged && !dpiChanged && !minStateChanged && !collapsedChanged && !fgHideChanged && lastResult != null)
            {
                return lastResult;
            }

            suspendedHwnd = IntPtr.Zero;
            currentOpacity = nextOpacity;
            winW = nextW;
            winH = nextH;
            winX = nextX;
            winY = nextY;
            collapsed = nextCollapsed;
            if (explicitPos) hasCustomPosition = true;

            // Always unregister any prior thumbnail before registering a new one
            if (needRegister)
            {
                UnregisterThumbnail();
                IntPtr newThumb;
                int hr = Native.DwmRegisterThumbnail(source.Handle, targetHwnd, out newThumb);
                if (hr != 0 || newThumb == IntPtr.Zero)
                {
                    Clear();
                    result["hr"] = hr;
                    result["drew"] = false;
                    return result;
                }
                thumbHandle = newThumb;
                sourceHwnd = targetHwnd;
                HideMiniDot();
            }

            RefreshSizeButtonLabel();
            ApplyHeaderCollapsedChrome();
            UpdateHeaderState(isIconic);

            int srcW = lastSrcW;
            int srcH = lastSrcH;
            if (shouldHideForFg)
            {
                HideForForeground();
                // Still query source size once so response metadata is populated.
                Native.SIZE qsz;
                if (thumbHandle != IntPtr.Zero && Native.DwmQueryThumbnailSourceSize(thumbHandle, out qsz) == 0 && qsz.cx > 0 && qsz.cy > 0)
                {
                    srcW = qsz.cx; srcH = qsz.cy;
                    lastSrcW = srcW; lastSrcH = srcH;
                }
            }
            else
            {
                hiddenForForeground = false;
                if (collapsed)
                {
                    PlaceCollapsedHeader(winX, winY, winW, true);
                    Native.SIZE qsz;
                    if (thumbHandle != IntPtr.Zero && Native.DwmQueryThumbnailSourceSize(thumbHandle, out qsz) == 0 && qsz.cx > 0 && qsz.cy > 0)
                    {
                        srcW = qsz.cx; srcH = qsz.cy;
                        lastSrcW = srcW; lastSrcH = srcH;
                    }
                }
                else
                {
                    // Place window (register happened first so DWM has the handle ready)
                    PlaceCard(winX, winY, winW, winH, collapsedChanged || fgHideChanged);

                    int updateHr;
                    if (!UpdateThumbnailLayout(out updateHr, out srcW, out srcH))
                    {
                        Clear();
                        result["hr"] = updateHr;
                        result["drew"] = false;
                        return result;
                    }
                }
            }

            watchTickCount = 0;
            watchTimer.Start();

            result["hr"] = 0;
            result["drew"] = true;
            result["hwnd"] = targetHwnd.ToInt64();
            result["cardHwnd"] = source.Handle.ToInt64();
            result["headerHwnd"] = headerSource.Handle.ToInt64();
            result["dotHwnd"] = miniDotLayer.Handle.ToInt64();
            result["opacity"] = (int)currentOpacity;
            result["minimized"] = isIconic;
            result["collapsed"] = collapsed;
            result["smartHide"] = smartHide;
            result["hiddenForForeground"] = hiddenForForeground;
            result["preset"] = PresetLabels[CurrentPresetIndex()];
            result["title"] = titleText.Text;
            result["source"] = new Dictionary<string, object> { { "w", srcW }, { "h", srcH } };
            result["dest"] = new Dictionary<string, object>
            {
                { "x", winX }, { "y", winY }, { "w", winW }, { "h", winH },
                { "visibleH", hiddenForForeground ? 0 : (collapsed ? HeaderHeightPx : winH) },
                { "thumbLeft", destLeftPx }, { "thumbTop", destTopPx },
                { "thumbRight", destRightPx }, { "thumbBottom", destBottomPx }
            };
            lastResult = result;
            return result;
        }

        internal void MirrorPointer(IntPtr targetHwnd, double screenX, double screenY, bool isClick)
        {
            if (!visible || collapsed || hiddenForForeground || disposed || sourceHwnd == IntPtr.Zero) return;
            if (targetHwnd != IntPtr.Zero && targetHwnd != sourceHwnd) return;

            Native.RECT srcBounds;
            if (!Native.TryBounds(sourceHwnd, out srcBounds)) return;
            // Unify normalization dimensions with DwmQueryThumbnailSourceSize (lastSrcW/H) to avoid ~1.3% drift
            double sw = lastSrcW > 0 ? lastSrcW : (srcBounds.Right - srcBounds.Left);
            double sh = lastSrcH > 0 ? lastSrcH : (srcBounds.Bottom - srcBounds.Top);
            if (sw <= 1 || sh <= 1) return;

            double nx = (screenX - srcBounds.Left) / sw;
            double ny = (screenY - srcBounds.Top) / sh;
            if (nx < 0) nx = 0; if (nx > 1) nx = 1;
            if (ny < 0) ny = 0; if (ny > 1) ny = 1;

            int thumbW = destRightPx - destLeftPx;
            int thumbH = destBottomPx - destTopPx;
            if (thumbW < 4 || thumbH < 4) return;

            miniDotLayer.Place(winX + destLeftPx, winY + destTopPx, thumbW, thumbH);
            // Belt-and-suspenders: always keep miniDotLayer above the opaque PiP card in topmost Z-order
            Native.SetWindowPos(miniDotLayer.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);

            double s = miniDotLayer.Scale;
            if (s <= 0) s = 1.0;

            double localX = (nx * thumbW) / s;
            double localY = (ny * thumbH) / s;

            Canvas.SetLeft(miniCore, localX - miniCore.Width / 2.0);
            Canvas.SetTop(miniCore, localY - miniCore.Height / 2.0);
            Canvas.SetLeft(miniGlow, localX - miniGlow.Width / 2.0);
            Canvas.SetTop(miniGlow, localY - miniGlow.Height / 2.0);
            Canvas.SetLeft(miniRipple, localX - miniRipple.Width / 2.0);
            Canvas.SetTop(miniRipple, localY - miniRipple.Height / 2.0);

            miniCore.Opacity = 0.96;
            miniGlow.Opacity = 0.85;

            if (isClick)
            {
                var scaleAnim = new DoubleAnimation(0.5, 2.1, TimeSpan.FromMilliseconds(360))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                var opAnim = new DoubleAnimation(0.95, 0.0, TimeSpan.FromMilliseconds(360));
                miniRippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                miniRippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                miniRipple.BeginAnimation(UIElement.OpacityProperty, opAnim);
            }
        }

        internal void HideMiniDot()
        {
            miniCore.Opacity = 0;
            miniGlow.Opacity = 0;
            miniRipple.BeginAnimation(UIElement.OpacityProperty, null);
            miniRipple.Opacity = 0;
            if (miniDotLayer != null) miniDotLayer.Hide();
        }

        private void HideForForeground()
        {
            hiddenForForeground = true;
            HideMiniDot();
            if (visible)
            {
                visible = false;
                Native.ShowWindow(headerSource.Handle, SW_HIDE);
                Native.ShowWindow(source.Handle, SW_HIDE);
            }
        }

        internal void Clear()
        {
            watchTimer.Stop();
            UnregisterThumbnail();
            sourceHwnd = IntPtr.Zero;
            suspendedHwnd = IntPtr.Zero;
            hiddenForForeground = false;
            lastSrcW = 0;
            lastSrcH = 0;
            lastResult = null;
            HideMiniDot();
            if (visible)
            {
                visible = false;
                Native.ShowWindow(headerSource.Handle, SW_HIDE);
                Native.ShowWindow(source.Handle, SW_HIDE);
            }
        }

        private void SuspendForMinimize(IntPtr target = default(IntPtr))
        {
            IntPtr saved = target != IntPtr.Zero ? target : sourceHwnd;
            UnregisterThumbnail();
            sourceHwnd = IntPtr.Zero;
            hiddenForForeground = false;
            lastSrcW = 0;
            lastSrcH = 0;
            lastResult = null;
            HideMiniDot();
            if (visible)
            {
                visible = false;
                Native.ShowWindow(headerSource.Handle, SW_HIDE);
                Native.ShowWindow(source.Handle, SW_HIDE);
            }
            suspendedHwnd = saved;
            if (suspendedHwnd != IntPtr.Zero && !watchTimer.IsEnabled)
            {
                watchTimer.Start();
            }
        }

        private void UnregisterThumbnail()
        {
            if (thumbHandle != IntPtr.Zero)
            {
                try { Native.DwmUnregisterThumbnail(thumbHandle); }
                catch (Exception) { }
                thumbHandle = IntPtr.Zero;
            }
        }

        private void ComputeDefaultPosition(IntPtr targetHwnd, out int x, out int y)
        {
            // When target is minimized (bounds at -32000,-32000), anchor PiP to the user's current foreground monitor.
            IntPtr monitorAnchor = (targetHwnd != IntPtr.Zero && !Native.IsIconic(targetHwnd))
                ? targetHwnd
                : Native.GetForegroundWindow();
            Native.RECT work;
            if (!Native.TryMonitorWorkArea(monitorAnchor, out work))
            {
                work = new Native.RECT
                {
                    Left = 0,
                    Top = 0,
                    Right = Native.GetSystemMetrics(Native.SM_CXSCREEN),
                    Bottom = Native.GetSystemMetrics(Native.SM_CYSCREEN) - 48
                };
            }
            x = Math.Max(work.Left + 12, work.Right - winW - DefaultMarginPx);
            y = Math.Max(work.Top + 12, work.Bottom - winH - DefaultMarginPx);
        }

        private void PlaceCard(int x, int y, int width, int height, bool forceShow = false)
        {
            double s = Scale;
            if (s <= 0) s = 1.0;
            if (!forceShow && visible && x == shownWinX && y == shownWinY && width == shownWinW && height == shownWinH && Math.Abs(s - shownScale) < 0.001) return;
            int headerPx = Math.Max(16, (int)Math.Ceiling(HeaderHeightDip * s));
            cardBorder.Width = width / s;
            cardBorder.Height = height / s;
            headerBar.Width = width / s;
            headerBar.Height = headerPx / s;
            uint flags = Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING;
            if (!visible || forceShow) flags |= Native.SWP_SHOWWINDOW;
            Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, x, y, width, height, flags);
            Native.SetWindowPos(headerSource.Handle, Native.HWND_TOPMOST, x, y, width, headerPx, flags);
            visible = true;
            shownWinX = x;
            shownWinY = y;
            shownWinW = width;
            shownWinH = height;
            shownScale = s;
        }

        private void PlaceCollapsedHeader(int x, int y, int width, bool forceShow = false)
        {
            double s = Scale;
            if (s <= 0) s = 1.0;
            int headerPx = Math.Max(16, (int)Math.Ceiling(HeaderHeightDip * s));
            HideMiniDot();
            Native.ShowWindow(source.Handle, SW_HIDE);
            headerBar.Width = width / s;
            headerBar.Height = headerPx / s;
            uint flags = Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING;
            if (!visible || forceShow) flags |= Native.SWP_SHOWWINDOW;
            Native.SetWindowPos(headerSource.Handle, Native.HWND_TOPMOST, x, y, width, headerPx, flags);
            visible = true;
            shownWinX = x;
            shownWinY = y;
            shownWinW = width;
            shownWinH = headerPx;
            shownScale = s;
        }

        private bool UpdateThumbnailLayout(out int hr, out int srcW, out int srcH)
        {
            hr = 0;
            srcW = 0;
            srcH = 0;
            if (thumbHandle == IntPtr.Zero) { hr = -1; return false; }

            Native.SIZE sz;
            int qhr = Native.DwmQueryThumbnailSourceSize(thumbHandle, out sz);
            if (qhr != 0 || sz.cx <= 0 || sz.cy <= 0)
            {
                // Fallback to TryBounds if DWM hasn't reported size yet
                Native.RECT b;
                if (Native.TryBounds(sourceHwnd, out b))
                {
                    sz.cx = Math.Max(1, b.Right - b.Left);
                    sz.cy = Math.Max(1, b.Bottom - b.Top);
                }
                else
                {
                    hr = qhr != 0 ? qhr : -3;
                    return false;
                }
            }
            srcW = sz.cx;
            srcH = sz.cy;
            lastSrcW = srcW;
            lastSrcH = srcH;

            double s = Scale;
            if (s <= 0) s = 1.0;
            int headerPx = (int)Math.Ceiling(HeaderHeightDip * s);
            int padPx = (int)Math.Ceiling(FramePadDip * s);

            int availL = padPx;
            int availT = headerPx + padPx;
            int availR = Math.Max(availL + 16, winW - padPx);
            int availB = Math.Max(availT + 16, winH - padPx);
            int availW = availR - availL;
            int availH = availB - availT;

            // Preserve source aspect ratio inside the viewport (never stretch/distort)
            double scaleX = (double)availW / srcW;
            double scaleY = (double)availH / srcH;
            double fit = Math.Min(scaleX, scaleY);
            int drawW = Math.Max(1, (int)Math.Round(srcW * fit));
            int drawH = Math.Max(1, (int)Math.Round(srcH * fit));
            int offsetX = availL + (availW - drawW) / 2;
            int offsetY = availT + (availH - drawH) / 2;

            destLeftPx = offsetX;
            destTopPx = offsetY;
            destRightPx = offsetX + drawW;
            destBottomPx = offsetY + drawH;

            var props = new Native.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 0x1 | 0x4 | 0x8, // RECTDESTINATION | OPACITY | VISIBLE
                rcDestination = new Native.RECT
                {
                    Left = destLeftPx,
                    Top = destTopPx,
                    Right = destRightPx,
                    Bottom = destBottomPx
                },
                opacity = currentOpacity,
                fVisible = true,
                fSourceClientAreaOnly = false
            };

            hr = Native.DwmUpdateThumbnailProperties(thumbHandle, ref props);
            return hr == 0;
        }

        private void RefreshBgModeButtonVisual()
        {
            if (lastSourceMinimized)
            {
                bgModeBtn.Width = 56;
                bgModeText.Text = "恢复实时";
                bgModeText.Foreground = new SolidColorBrush(Color.FromRgb(253, 224, 71));
                bgModeBtn.Background = new SolidColorBrush(Color.FromArgb(48, 245, 158, 11));
                bgModeBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 245, 158, 11));
            }
            else
            {
                bgModeBtn.Width = 38;
                bgModeText.Text = "置底";
                bgModeText.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                bgModeBtn.Background = new SolidColorBrush(Color.FromArgb(35, 148, 163, 184));
                bgModeBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(75, 148, 163, 184));
            }
        }

        private void UpdateHeaderState(bool isMinimized)
        {
            lastSourceMinimized = isMinimized;
            liveDot.Fill = isMinimized
                ? new SolidColorBrush(Color.FromRgb(245, 158, 11))
                : new SolidColorBrush(accentColor);
            RefreshBgModeButtonVisual();
            UpdateWindowTitle();
        }

        private void UpdateWindowTitle()
        {
            string raw = Native.GetWindowTitle(sourceHwnd);
            string prefix = lastSourceMinimized ? "已最小化" : "实时预览";
            titleText.Text = string.IsNullOrEmpty(raw) ? prefix : (prefix + " · " + raw);
        }

        private void OnWatchTick(object sender, EventArgs e)
        {
            try
            {
                if (suspendedHwnd != IntPtr.Zero)
                {
                    if (!Native.IsWindow(suspendedHwnd))
                    {
                        suspendedHwnd = IntPtr.Zero;
                        watchTimer.Stop();
                        return;
                    }
                    if (!userClosed && Native.TryPreviewable(suspendedHwnd))
                    {
                        IntPtr restoreTarget = suspendedHwnd;
                        suspendedHwnd = IntPtr.Zero;
                        ShowPreview(restoreTarget, null, null, null, null, currentOpacity, false);
                    }
                    return;
                }

                if ((!visible && !hiddenForForeground) || sourceHwnd == IntPtr.Zero) { watchTimer.Stop(); return; }
                if (!Native.IsWindow(sourceHwnd))
                {
                    Clear();
                    return;
                }
                // Only suspend when target is truly hidden (e.g. closed to tray) or cloaked;
                // minimized windows stay pinned & visible on top of the user's screen using DWM's retained surface!
                if (!Native.TryPreviewable(sourceHwnd))
                {
                    SuspendForMinimize();
                    return;
                }
                // Smart foreground hide: hide PiP automatically when the user brings the target window itself to foreground,
                // and pop it straight back in place once the user returns to Antigravity or another window!
                bool shouldHide = smartHide && Native.IsRootForeground(sourceHwnd);
                if (shouldHide)
                {
                    if (!hiddenForForeground)
                    {
                        HideForForeground();
                        if (lastResult != null) lastResult["hiddenForForeground"] = true;
                    }
                    return;
                }
                else if (hiddenForForeground)
                {
                    hiddenForForeground = false;
                    ApplyHeaderCollapsedChrome();
                    if (collapsed)
                    {
                        PlaceCollapsedHeader(winX, winY, winW, true);
                    }
                    else
                    {
                        PlaceCard(winX, winY, winW, winH, true);
                        int hr, w, h;
                        UpdateThumbnailLayout(out hr, out w, out h);
                    }
                    if (lastResult != null) lastResult["hiddenForForeground"] = false;
                }

                bool nowMin = Native.IsIconic(sourceHwnd);
                if (nowMin != lastSourceMinimized)
                {
                    if (nowMin) HideMiniDot();
                    UpdateHeaderState(nowMin);
                    if (lastResult != null)
                    {
                        lastResult["minimized"] = nowMin;
                        lastResult["title"] = titleText.Text;
                    }
                }
                Native.SIZE sz;
                if (!collapsed && thumbHandle != IntPtr.Zero && Native.DwmQueryThumbnailSourceSize(thumbHandle, out sz) == 0)
                {
                    if (sz.cx != lastSrcW || sz.cy != lastSrcH)
                    {
                        int hr, w, h;
                        UpdateThumbnailLayout(out hr, out w, out h);
                    }
                }
                if (Math.Abs(Scale - shownScale) >= 0.001) RefreshForDpiChange();
                watchTickCount++;
                if ((watchTickCount % 4) == 0) UpdateWindowTitle();
            }
            catch (Exception) { }
        }

        // ---- P2: Dragging header & one-click send-behind without stealing focus ----

        private void OnBgModeClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            IntPtr target = sourceHwnd;
            if (target == IntPtr.Zero || !Native.IsWindow(target)) return;
            try
            {
                if (Native.IsIconic(target))
                {
                    // Restore strictly behind all visible user windows (HWND_BOTTOM) so Antigravity stays on top & PiP resumes 60fps live!
                    Native.ShowWindowAsync(target, Native.SW_SHOWNOACTIVATE);
                    int tries = 0;
                    var pushTimer = new DispatcherTimer(DispatcherPriority.Render, dispatcher) { Interval = TimeSpan.FromMilliseconds(25) };
                    pushTimer.Tick += delegate
                    {
                        tries++;
                        if (!Native.IsWindow(target) || tries > 10)
                        {
                            pushTimer.Stop();
                            return;
                        }
                        if (!Native.IsIconic(target))
                        {
                            Native.SetWindowPos(target, Native.HWND_BOTTOM, 0, 0, 0, 0,
                                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                            if (tries >= 3) pushTimer.Stop();
                        }
                    };
                    pushTimer.Start();
                }
                else
                {
                    // Push behind all user windows without minimizing, keeping 60fps live DWM streaming on top of Antigravity.
                    Native.SetWindowPos(target, Native.HWND_BOTTOM, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                }
            }
            catch (Exception) { }
        }

        private void OnSizeClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (disposed || (!visible && !hiddenForForeground)) return;
            int nextIdx = (CurrentPresetIndex() + 1) % PresetWidths.Length;
            int newW = PresetWidths[nextIdx];
            int newH = PresetHeights[nextIdx];

            // Anchor expansion/contraction to the nearest horizontal/vertical monitor edge so the card grows inward cleanly.
            Native.RECT work;
            if (Native.TryMonitorWorkAreaFromPoint(winX + winW / 2, winY + (collapsed ? HeaderHeightPx : winH) / 2, out work))
            {
                int midX = (work.Left + work.Right) / 2;
                int midY = (work.Top + work.Bottom) / 2;
                if (winX + winW / 2 > midX) winX = winX + winW - newW;
                if (!collapsed && (winY + winH / 2 > midY)) winY = winY + winH - newH;
            }
            winW = newW;
            winH = newH;
            hasCustomPosition = true;
            ClampPositionToWorkArea(ref winX, ref winY, winW, collapsed ? HeaderHeightPx : winH);
            RefreshSizeButtonLabel();

            if (visible)
            {
                if (collapsed)
                {
                    PlaceCollapsedHeader(winX, winY, winW, false);
                }
                else
                {
                    PlaceCard(winX, winY, winW, winH, false);
                    int hr, w, h;
                    UpdateThumbnailLayout(out hr, out w, out h);
                    if (miniCore.Opacity > 0)
                    {
                        int thumbW = destRightPx - destLeftPx;
                        int thumbH = destBottomPx - destTopPx;
                        if (thumbW >= 4 && thumbH >= 4)
                        {
                            miniDotLayer.Place(winX + destLeftPx, winY + destTopPx, thumbW, thumbH);
                            Native.SetWindowPos(miniDotLayer.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                        }
                    }
                }
            }
            lastResult = null;
            EmitState("resized", PresetLabels[nextIdx]);
        }

        private void ToggleCollapsed()
        {
            if (disposed || !visible) return;
            collapsed = !collapsed;
            ApplyHeaderCollapsedChrome();
            if (collapsed)
            {
                PlaceCollapsedHeader(winX, winY, winW, false);
            }
            else
            {
                ClampPositionToWorkArea(ref winX, ref winY, winW, winH);
                PlaceCard(winX, winY, winW, winH, true);
                int hr, w, h;
                UpdateThumbnailLayout(out hr, out w, out h);
            }
            lastResult = null;
            EmitState(collapsed ? "collapsed" : "expanded", null);
        }

        private void OnCloseClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            userClosed = true;
            Clear();
            EmitState("closed", null, false);
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled) return;
            long nowMs = Environment.TickCount & int.MaxValue;
            Point localPos = e.GetPosition(headerBar);
            bool isDbl = (e.ClickCount >= 2)
                || (lastHeaderClickMs != 0
                    && (nowMs - lastHeaderClickMs) >= 0
                    && (nowMs - lastHeaderClickMs) <= 450
                    && Math.Abs(localPos.X - lastHeaderClickX) <= 8.0
                    && Math.Abs(localPos.Y - lastHeaderClickY) <= 8.0);
            if (isDbl)
            {
                lastHeaderClickMs = 0;
                e.Handled = true;
                ToggleCollapsed();
                return;
            }
            lastHeaderClickMs = nowMs;
            lastHeaderClickX = localPos.X;
            lastHeaderClickY = localPos.Y;
            dragging = true;
            dragMoved = false;
            Native.GetCursorPos(out dragStartCursor);
            dragStartWinX = winX;
            dragStartWinY = winY;
            headerBar.CaptureMouse();
            e.Handled = true;
        }

        private void OnHeaderMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            int nx = dragStartWinX + (cur.x - dragStartCursor.x);
            int ny = dragStartWinY + (cur.y - dragStartCursor.y);
            if (nx == winX && ny == winY) return;
            if (Math.Abs(nx - dragStartWinX) >= 2 || Math.Abs(ny - dragStartWinY) >= 2) dragMoved = true;
            winX = nx;
            winY = ny;
            shownWinX = nx;
            shownWinY = ny;
            hasCustomPosition = true;
            SyncDestXY();
            if (!collapsed)
            {
                Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, winX, winY, winW, winH,
                    Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            }
            Native.SetWindowPos(headerSource.Handle, Native.HWND_TOPMOST, winX, winY, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            if (Math.Abs(Scale - shownScale) >= 0.001) RefreshForDpiChange();
            if (!collapsed && miniCore.Opacity > 0)
            {
                int thumbW = destRightPx - destLeftPx;
                int thumbH = destBottomPx - destTopPx;
                if (thumbW >= 4 && thumbH >= 4)
                {
                    miniDotLayer.Place(winX + destLeftPx, winY + destTopPx, thumbW, thumbH);
                    Native.SetWindowPos(miniDotLayer.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                }
            }
        }

        private void OnHeaderMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            headerBar.ReleaseMouseCapture();
            e.Handled = true;
            if (dragMoved)
            {
                lastHeaderClickMs = 0;
                int curH = collapsed ? HeaderHeightPx : winH;
                SnapAndClampPosition(ref winX, ref winY, winW, curH);
                shownWinX = winX;
                shownWinY = winY;
                SyncDestXY();
                if (!collapsed)
                {
                    Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, winX, winY, winW, winH,
                        Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                }
                Native.SetWindowPos(headerSource.Handle, Native.HWND_TOPMOST, winX, winY, 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                if (!collapsed && miniCore.Opacity > 0)
                {
                    int thumbW = destRightPx - destLeftPx;
                    int thumbH = destBottomPx - destTopPx;
                    if (thumbW >= 4 && thumbH >= 4)
                    {
                        miniDotLayer.Place(winX + destLeftPx, winY + destTopPx, thumbW, thumbH);
                        Native.SetWindowPos(miniDotLayer.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                    }
                }
                EmitState("moved", null);
            }
        }

        private void SyncDestXY()
        {
            if (lastResult == null) return;
            object destObj;
            if (lastResult.TryGetValue("dest", out destObj) && destObj is Dictionary<string, object>)
            {
                var destDict = (Dictionary<string, object>)destObj;
                destDict["x"] = winX;
                destDict["y"] = winY;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { Clear(); } catch (Exception) { }
            try { if (miniDotLayer != null) miniDotLayer.Dispose(); } catch (Exception) { }
            try { headerSource.Dispose(); } catch (Exception) { }
            try { source.Dispose(); } catch (Exception) { }
        }
    }
}
