namespace TNTradePanel.Shared
{
    /// <summary>
    /// Setup prices, line visibility, loss limit and line style.
    /// </summary>
    public sealed class TradeSetup
    {
        public double LossLimitUsd { get; set; } = 100;

        /// <summary>When true, quantity is FixedContracts. Otherwise quantity is sized from LossLimitUsd.</summary>
        public bool UseFixedContracts { get; set; }

        /// <summary>Order quantity used when <see cref="UseFixedContracts"/> is true.</summary>
        public double FixedContracts { get; set; } = 1;

        public double? Entry { get; set; }
        public double? StopLoss { get; set; }
        public double? TakeProfit { get; set; }
        public double? BreakEven { get; set; }
        /// <summary>Close-through exit. A finished candle close beyond this price flattens; a wick does not.</summary>
        public double? CloseThrough { get; set; }

        public bool ShowEntry { get; set; }
        public bool ShowStop { get; set; }
        public bool ShowTakeProfit { get; set; }
        public bool ShowBreakEven { get; set; }
        public bool ShowCloseThrough { get; set; }
        public bool UseEntryLine { get; set; } = true;

        public int EntryColorArgb { get; set; } = unchecked((int)0xDC28A046);
        public int StopColorArgb { get; set; } = unchecked((int)0xDCC82828);
        public int TakeProfitColorArgb { get; set; } = unchecked((int)0xDCDC50A0);
        public int BreakEvenColorArgb { get; set; } = unchecked((int)0xDC8C3CC8);
        public int CloseThroughColorArgb { get; set; } = unchecked((int)0xDCE07814);
        public float LineWidth { get; set; } = 1.5f;
        /// <summary>0 Solid, 1 Dash, 2 Dot, 3 DashDot, 4 DashDotDot</summary>
        public int LineStyle { get; set; }

        /// <summary>Direction for next line placement: 1 long, -1 short.</summary>
        public int DrawDirection { get; set; } = 1;

        /// <summary>After entry, SL cannot widen beyond the stop captured at the last entry.</summary>
        public bool StopLocked { get; set; }
        /// <summary>Stop price captured at the last entry. A new entry overwrites it.</summary>
        public double? LockedStopFloor { get; set; }
        /// <summary>Stop distance in ticks from the entry price used at the last lock.</summary>
        public double LockedStopTicks { get; set; }

        /// <summary>True while a chart line is being dragged (panel must not correct).</summary>
        public bool Dragging { get; set; }

        /// <summary>Candle-based SL trailing (indicator moves SL past broken counter-candle groups).</summary>
        public bool ScalpingOn { get; set; }
        /// <summary>Ticks beyond the counter-candle group extreme for the scalping SL.</summary>
        public int ScalpOffsetTicks { get; set; } = 4;

        /// <summary>When true, a fresh touch of the chart MA flattens the account.</summary>
        public bool MaExitOn { get; set; }
        /// <summary>0 = SMA, 1 = EMA. Chart timeframe.</summary>
        public int MaType { get; set; }
        public int MaPeriod { get; set; } = 20;
        /// <summary>Increments on each new MA touch so a later setup post cannot drop the exit.</summary>
        public int MaExitPulse { get; set; }
        /// <summary>Ticks from the SL toward the price when the close-through line is first placed.</summary>
        public int CloseThroughOffsetTicks { get; set; } = 4;
        /// <summary>Increments when a finished candle closes beyond the close-through line.</summary>
        public int CloseThroughPulse { get; set; }

        /// <summary>Program-closes mode: TP1 and TP2 are gray draggable chart lines.</summary>
        public bool ShowProgramPartials { get; set; }
        /// <summary>TP1 distance as a percent of the entry↔SL risk. 0 hides the line.</summary>
        public double Partial1LevelPct { get; set; } = 100;
        /// <summary>TP2 distance as a percent of the entry↔SL risk. 0 hides the line.</summary>
        public double Partial2LevelPct { get; set; } = 200;
        /// <summary>Share of the open quantity closed at TP1.</summary>
        public double Partial1ClosePct { get; set; } = 50;
        /// <summary>Share of the quantity left after TP1, closed at TP2.</summary>
        public double Partial2ClosePct { get; set; } = 50;
        /// <summary>TP1 already sent for the open trade.</summary>
        public bool Partial1Done { get; set; }
        /// <summary>TP2 already sent for the open trade.</summary>
        public bool Partial2Done { get; set; }
        /// <summary>Armed entry↔SL distance. 0 means the chart derives it from the lines.</summary>
        public double ProgramPartialRisk { get; set; }
        /// <summary>Bumps when a TP1/TP2 drag changes the level, so the panel keeps that edit.</summary>
        public int PartialLevelRev { get; set; }

        /// <summary>Use Entry line price only when the line is actually visible (cleared after entry).</summary>
        public bool HasEntryLine =>
            this.UseEntryLine && this.ShowEntry && this.Entry.HasValue;

        public bool HasEntryAndStop =>
            Entry.HasValue && StopLoss.HasValue && Entry.Value != StopLoss.Value;

        public bool LinesVisible =>
            this.ShowEntry || this.ShowStop || this.ShowTakeProfit || this.ShowBreakEven || this.ShowCloseThrough
            || this.ShowProgramPartials;

        public int Direction
        {
            get
            {
                if (!this.HasEntryAndStop)
                    return 0;
                return this.StopLoss.Value < this.Entry.Value ? 1 : -1;
            }
        }

        public void ClearStopLine()
        {
            this.ShowStop = false;
            this.StopLoss = null;
            this.StopLocked = false;
            this.LockedStopFloor = null;
            this.LockedStopTicks = 0;
        }

        public void ClearLines()
        {
            this.ShowEntry = false;
            this.ShowStop = false;
            this.ShowTakeProfit = false;
            this.ShowBreakEven = false;
            this.ShowCloseThrough = false;
            this.Entry = null;
            this.StopLoss = null;
            this.TakeProfit = null;
            this.BreakEven = null;
            this.CloseThrough = null;
            this.StopLocked = false;
            this.LockedStopFloor = null;
            this.LockedStopTicks = 0;
        }

        /// <summary>
        /// Clears Entry and TP. Also used after entry: both became real orders;
        /// management lines (SL, BE) stay.
        /// </summary>
        public void ClearUnlockedLines()
        {
            this.ShowEntry = false;
            this.Entry = null;
            this.ShowTakeProfit = false;
            this.TakeProfit = null;
        }

        /// <summary>
        /// Locks the widen limit to the SL that is set right now.
        /// A later entry (scale-in) overwrites that baseline — the new distance is wherever the SL stands.
        /// </summary>
        public void LockStopAtCurrent(double? entry = null, double tickSize = 0)
        {
            if (!this.ShowStop || !this.StopLoss.HasValue)
                return;
            this.StopLocked = true;
            this.LockedStopFloor = this.StopLoss.Value;
            if (entry.HasValue && entry.Value > 0 && tickSize > 0)
                this.LockedStopTicks = Math.Abs(this.StopLoss.Value - entry.Value) / tickSize;
        }
    }
}
