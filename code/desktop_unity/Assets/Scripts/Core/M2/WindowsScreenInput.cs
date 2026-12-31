using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    internal sealed class WindowsScreenInput
    {
        private bool _selectDown, _revokeDown, _callDown, _ambientDown, _focusDown;
        private Vector2Int? _corner;
        private double _nextPoll, _lastMotion;
        private Vector2Int _cursor;
        private bool _cursorKnown;
        private IntPtr _foreground;
        public bool MouseQuiet { get; private set; }
        public bool ForegroundChanged { get; private set; }
        public bool Selecting => _corner.HasValue;
        public void ClearSelection() => _corner = null;

        public static Vector2Int Size => IsWindows ? new Vector2Int(GetSystemMetrics(0), GetSystemMetrics(1)) : default;
        private static bool IsWindows => Application.platform == RuntimePlatform.WindowsPlayer ||
            Application.platform == RuntimePlatform.WindowsEditor;

        public void PollActivity(double now, ScreenPerceptionProfile profile)
        {
            if (!IsWindows || now < _nextPoll) return;
            _nextPoll = now + Mathf.Max(0.03f, profile.activityPollSeconds);
            IntPtr foreground = GetForegroundWindow();
            ForegroundChanged = _foreground != IntPtr.Zero && foreground != _foreground;
            _foreground = foreground;
            if (GetCursorPos(out var point))
            {
                var cursor = new Vector2Int(point.X, point.Y);
                if (!_cursorKnown || (cursor - _cursor).sqrMagnitude > profile.mouseMovementPixels * profile.mouseMovementPixels)
                {
                    _cursorKnown = true;
                    _cursor = cursor;
                    _lastMotion = now;
                }
            }
            MouseQuiet = _cursorKnown && now - _lastMotion >= profile.mouseQuietSeconds;
        }

        // Isolated test only: feeds a fixed cursor fact into the identical
        // MouseQuiet formula without reading the OS cursor on a private desktop.
        internal void PollFixedCursorForIsolatedTest(double now, ScreenPerceptionProfile profile, Vector2Int cursor)
        {
            if (!IsWindows || now < _nextPoll) return;
            _nextPoll = now + Mathf.Max(0.03f, profile.activityPollSeconds);
            ForegroundChanged = false;
            if (!_cursorKnown || (cursor - _cursor).sqrMagnitude > profile.mouseMovementPixels * profile.mouseMovementPixels)
            {
                _cursorKnown = true;
                _cursor = cursor;
                _lastMotion = now;
            }
            MouseQuiet = _cursorKnown && now - _lastMotion >= profile.mouseQuietSeconds;
        }

        public void PollShortcuts(Action<RectInt> authorize, Action revoke, Action call, Action toggleAmbient,
            Action revokeAmbient, Action requestFocus)
        {
            if (!IsWindows) return;
            bool modifiers = Down(0x11) && Down(0x12);
            bool select = modifiers && Down(0x78); // F9
            bool cancel = modifiers && Down(0x79); // F10
            bool recall = modifiers && Down(0x77); // F8
            bool f7 = modifiers && Down(0x76);
            bool focus = f7 && Down(0x10); // Shift+F7 requests one OCR read under ambient authorization.
            bool ambient = f7 && !focus;
            if (cancel && !_revokeDown)
            {
                _corner = null;
                revokeAmbient();
                revoke();
            }
            else if (select && !_selectDown && GetCursorPos(out var point))
            {
                var cursor = new Vector2Int(point.X, point.Y);
                if (_corner.HasValue)
                {
                    Vector2Int a = _corner.Value;
                    _corner = null;
                    authorize(new RectInt(Vector2Int.Min(a, cursor), new Vector2Int(
                        Mathf.Abs(a.x - cursor.x), Mathf.Abs(a.y - cursor.y))));
                }
                else
                {
                    revoke();
                    _corner = cursor;
                }
            }
            if (recall && !_callDown) call();
            if (focus && !_focusDown && !_ambientDown && !cancel) requestFocus();
            if (ambient && !_ambientDown && !_focusDown && !cancel) toggleAmbient();
            _ambientDown = f7;
            _focusDown = focus;
            _selectDown = select;
            _revokeDown = cancel;
            _callDown = recall;
        }

        private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X; public int Y; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int metric);
    }
}
