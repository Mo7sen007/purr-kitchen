using System;

namespace PurrKitchen.Core
{
    public enum TimerState { Idle, Running, Grace, Completed, FailedFocus, FailedGiveUp }

    /// <summary>Why the app lost foreground, as classified by the platform layer.</summary>
    public enum FocusLossReason
    {
        LeftApp,        // home button / switched away -> starts grace (unless exempt)
        ScreenOff,      // power button -> NEVER a failure (spec §3.5)
        IncomingCall,   // exempt when the setting is on
        NotificationPeek // exempt when the setting is on
    }

    /// <summary>
    /// The heart of the app. Pure state machine over a monotonic clock:
    ///  - countdown uses elapsed monotonic time only (wall-clock changes do nothing)
    ///  - leaving the app starts a short grace window; returning inside it
    ///    resumes, letting it expire fails the session
    ///  - screen-off is always exempt; calls/notifications are setting-gated
    ///  - the timer keeps ticking during grace (you lose cooking time, and
    ///    repeatedly ducking out cannot pause your way to a free reward)
    /// </summary>
    public sealed class FocusSessionTimer
    {
        private readonly IMonotonicClock _clock;
        private long _startMs;
        private long _durationMs;
        private long _graceEndsMs;
        private bool _graceExtendedForScreenOff;

        public TimerState State { get; private set; } = TimerState.Idle;
        public int PlannedMinutes { get; private set; }
        public int GraceSeconds { get; set; } = 5;
        /// <summary>Grace while the display is off (power button): generous, so a screen-off can never lose a session.</summary>
        public int ScreenOffGraceSeconds { get; set; } = 120;
        public bool ExemptCalls { get; set; } = true;
        public bool ExemptNotifications { get; set; } = true;

        public FocusSessionTimer(IMonotonicClock clock) { _clock = clock; }

        public bool IsActive => State == TimerState.Running || State == TimerState.Grace;

        public void Start(int minutes)
        {
            if (minutes < 1) throw new ArgumentOutOfRangeException(nameof(minutes));
            PlannedMinutes = minutes;
            _durationMs = (long)minutes * 60_000;
            _startMs = _clock.ElapsedMilliseconds;
            _graceEndsMs = long.MaxValue;
            State = TimerState.Running;
        }

        public long ElapsedMs => Math.Max(0, _clock.ElapsedMilliseconds - _startMs);
        public long RemainingMs => Math.Max(0, _durationMs - ElapsedMs);
        public double Progress01 => _durationMs <= 0 ? 0 : Math.Min(1.0, ElapsedMs / (double)_durationMs);

        /// <summary>Seconds left before a grace window fails the session (0 when not in grace).</summary>
        public double GraceRemainingSeconds =>
            State == TimerState.Grace ? Math.Max(0, (_graceEndsMs - _clock.ElapsedMilliseconds) / 1000.0) : 0;

        /// <summary>Call every frame / tick. Returns true exactly once when the state changes.</summary>
        public bool Tick()
        {
            if (!IsActive) return false;
            // Completion wins ties: if the food finished before grace expired, it counts.
            if (ElapsedMs >= _durationMs) { State = TimerState.Completed; return true; }
            if (State == TimerState.Grace && _clock.ElapsedMilliseconds >= _graceEndsMs)
            { State = TimerState.FailedFocus; return true; }
            return false;
        }

        /// <summary>Called when the display is confirmed off: extend an active grace generously.</summary>
        public void ExtendGraceForScreenOff()
        {
            if (State != TimerState.Grace || _graceExtendedForScreenOff) return;
            _graceExtendedForScreenOff = true;
            _graceEndsMs = Math.Max(_graceEndsMs, _clock.ElapsedMilliseconds + ScreenOffGraceSeconds * 1000L);
        }

        /// <summary>Cancel a grace window (e.g. a focus-out that turned out not to be leaving the app).</summary>
        public void CancelGrace()
        {
            if (State != TimerState.Grace) return;
            State = TimerState.Running;
            _graceEndsMs = long.MaxValue;
            _graceExtendedForScreenOff = false;
        }

        public void NotifyFocusLost(FocusLossReason reason)
        {
            if (!IsActive) return;
            if (reason == FocusLossReason.ScreenOff && State == TimerState.Grace)
            {
                ExtendGraceForScreenOff();
                return;
            }
            switch (reason)
            {
                case FocusLossReason.ScreenOff:
                    return; // power button: explicitly not a failure
                case FocusLossReason.IncomingCall when ExemptCalls:
                    return;
                case FocusLossReason.NotificationPeek when ExemptNotifications:
                    return;
            }
            if (State == TimerState.Running)
            {
                State = TimerState.Grace;
                _graceEndsMs = _clock.ElapsedMilliseconds + GraceSeconds * 1000L;
            }
        }

        public void NotifyFocusRegained()
        {
            if (State == TimerState.Grace)
            {
                _graceExtendedForScreenOff = false;
                // Tick first: if grace already expired, this is a failure, not a rescue.
                if (!Tick() || State == TimerState.Grace) State = TimerState.Running;
            }
        }

        public void GiveUp()
        {
            if (IsActive) State = TimerState.FailedGiveUp;
        }

        /// <summary>Debug-menu fast-forward (dev builds only).</summary>
        public void DebugSkipToEnd()
        {
            if (IsActive) _startMs = _clock.ElapsedMilliseconds - _durationMs;
        }
    }
}
