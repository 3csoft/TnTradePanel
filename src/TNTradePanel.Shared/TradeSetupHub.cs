using System.Text.RegularExpressions;
using TradingPlatform.BusinessLayer;

namespace TNTradePanel.Shared
{
    /// <summary>
    /// Plugin ↔ indicator bus. Quantower loads scripts' Shared DLL in a separate ALC,
    /// so command and setup travel via AppDomain.SetData strings, not static events.
    /// Each product root (MNQ, MGC, …) has its own slot, so two charts do not share lines or commands.
    /// </summary>
    public static class TradeSetupHub
    {
        public const string DrawLinesCommand = "DrawLines";
        public const string DrawBeCommand = "DrawBe";
        public const string DrawCloseThroughCommand = "DrawCloseThrough";
        public const string ClearLinesCommand = "ClearLines";
        public const string OrientCommand = "Orient";
        public const string SetupCommand = "Setup";
        public const string ScalpStopCommand = "ScalpStop";
        public const string MaExitCommand = "MaExit";
        public const string CloseThroughCommand = "CloseThrough";

        private const string KeyPrefix = "TNTradePanel.Hub.";
        private static readonly Regex ContractSuffix = new Regex(
            @"^(?<root>[A-Z][A-Z0-9]*?)(?<mon>[FGHJKMNQUVXZ])(?<yr>\d{1,2})$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static readonly object Sync = new object();

        /// <summary>Per-ALC copy. The other side learns about it only through <see cref="TryPull"/>.</summary>
        private static readonly Dictionary<string, TradeSetup> Local =
            new Dictionary<string, TradeSetup>(StringComparer.Ordinal);

        /// <summary>
        /// Product root used as the bus address. MNQ and MNQZ6.CME share a slot; MNQ and MGC do not.
        /// </summary>
        public static string KeyFor(Symbol symbol)
        {
            if (symbol == null)
                return "_";

            string name = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(symbol.Name))
                    name = symbol.Name;
                else if (!string.IsNullOrWhiteSpace(symbol.Id))
                    name = symbol.Id;
            }
            catch
            {
            }

            return RootKey(name);
        }

        public static string RootKey(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "_";

            string stripped = name.Trim();
            int dot = stripped.IndexOf('.');
            if (dot > 0)
                stripped = stripped.Substring(0, dot);
            int colon = stripped.IndexOf(':');
            if (colon > 0)
                stripped = stripped.Substring(0, colon);
            int space = stripped.IndexOf(' ');
            if (space > 0)
                stripped = stripped.Substring(0, space);

            string compact = stripped.ToUpperInvariant();
            Match match = ContractSuffix.Match(compact);
            if (match.Success && match.Groups["root"].Value.Length >= 2)
                return match.Groups["root"].Value;
            return compact.Length == 0 ? "_" : compact;
        }

        public static TradeSetup Get(string symbolKey)
        {
            symbolKey = Normalize(symbolKey);
            lock (Sync)
            {
                if (!Local.TryGetValue(symbolKey, out TradeSetup setup))
                {
                    setup = new TradeSetup();
                    Local[symbolKey] = setup;
                }

                return setup;
            }
        }

        public static int ListenerCount(string symbolKey)
        {
            return ToInt(AppDomain.CurrentDomain.GetData(Slot(symbolKey, "Listeners")));
        }

        public static void AddListener(string symbolKey)
        {
            symbolKey = Normalize(symbolKey);
            lock (Sync)
                AppDomain.CurrentDomain.SetData(Slot(symbolKey, "Listeners"), ListenerCount(symbolKey) + 1);
        }

        public static void RemoveListener(string symbolKey)
        {
            symbolKey = Normalize(symbolKey);
            lock (Sync)
                AppDomain.CurrentDomain.SetData(Slot(symbolKey, "Listeners"), Math.Max(0, ListenerCount(symbolKey) - 1));
        }

        public static void RequestDrawLines(string symbolKey) => Post(symbolKey, DrawLinesCommand);

        public static void RequestDrawBe(string symbolKey) => Post(symbolKey, DrawBeCommand);

        public static void RequestDrawCloseThrough(string symbolKey) => Post(symbolKey, DrawCloseThroughCommand);

        public static void RequestClearLines(string symbolKey) => Post(symbolKey, ClearLinesCommand);

        public static void RequestOrient(string symbolKey) => Post(symbolKey, OrientCommand);

        public static void NotifySetupChanged(string symbolKey) => Post(symbolKey, SetupCommand);

        /// <summary>Setup change caused by the scalping trail (SL moved).</summary>
        public static void NotifyScalpStop(string symbolKey) => Post(symbolKey, ScalpStopCommand);

        /// <summary>Chart price has just touched the configured MA.</summary>
        public static void NotifyMaExit(string symbolKey) => Post(symbolKey, MaExitCommand);

        /// <summary>A finished candle closed beyond the close-through line.</summary>
        public static void NotifyCloseThrough(string symbolKey) => Post(symbolKey, CloseThroughCommand);

        public static bool TryPull(string symbolKey, ref int lastSeq, out string command)
        {
            symbolKey = Normalize(symbolKey);
            command = null;
            int seq;
            string payload;
            lock (Sync)
            {
                seq = ToInt(AppDomain.CurrentDomain.GetData(Slot(symbolKey, "Seq")));
                if (seq == lastSeq)
                    return false;
                command = AppDomain.CurrentDomain.GetData(Slot(symbolKey, "Cmd")) as string;
                payload = AppDomain.CurrentDomain.GetData(Slot(symbolKey, "Payload")) as string;
                lastSeq = seq;
            }

            TradeSetup parsed = Parse(payload);
            lock (Sync)
                Copy(parsed, Get(symbolKey));
            return true;
        }

        private static void Post(string symbolKey, string command)
        {
            symbolKey = Normalize(symbolKey);
            string payload;
            lock (Sync)
                payload = Format(Get(symbolKey));

            lock (Sync)
            {
                AppDomain.CurrentDomain.SetData(Slot(symbolKey, "Payload"), payload);
                AppDomain.CurrentDomain.SetData(Slot(symbolKey, "Cmd"), command ?? SetupCommand);
                string seqKey = Slot(symbolKey, "Seq");
                AppDomain.CurrentDomain.SetData(seqKey, ToInt(AppDomain.CurrentDomain.GetData(seqKey)) + 1);
            }
        }

        private static string Slot(string symbolKey, string part)
        {
            return KeyPrefix + Normalize(symbolKey) + "." + part;
        }

        private static string Normalize(string symbolKey)
        {
            return string.IsNullOrWhiteSpace(symbolKey) ? "_" : symbolKey;
        }

        private static void Copy(TradeSetup from, TradeSetup to)
        {
            if (from == null || to == null)
                return;
            to.LossLimitUsd = from.LossLimitUsd;
            to.UseFixedContracts = from.UseFixedContracts;
            to.FixedContracts = from.FixedContracts;
            to.Entry = from.Entry;
            to.StopLoss = from.StopLoss;
            to.TakeProfit = from.TakeProfit;
            to.BreakEven = from.BreakEven;
            to.CloseThrough = from.CloseThrough;
            to.ShowEntry = from.ShowEntry;
            to.ShowStop = from.ShowStop;
            to.ShowTakeProfit = from.ShowTakeProfit;
            to.ShowBreakEven = from.ShowBreakEven;
            to.ShowCloseThrough = from.ShowCloseThrough;
            to.UseEntryLine = from.UseEntryLine;
            to.EntryColorArgb = from.EntryColorArgb;
            to.StopColorArgb = from.StopColorArgb;
            to.TakeProfitColorArgb = from.TakeProfitColorArgb;
            to.BreakEvenColorArgb = from.BreakEvenColorArgb;
            to.CloseThroughColorArgb = from.CloseThroughColorArgb;
            to.LineWidth = from.LineWidth;
            to.LineStyle = from.LineStyle;
            to.StopLocked = from.StopLocked;
            to.LockedStopFloor = from.LockedStopFloor;
            to.LockedStopTicks = from.LockedStopTicks;
            to.DrawDirection = from.DrawDirection;
            to.Dragging = from.Dragging;
            to.ScalpingOn = from.ScalpingOn;
            to.ScalpOffsetTicks = from.ScalpOffsetTicks;
            to.MaExitOn = from.MaExitOn;
            to.MaType = from.MaType;
            to.MaPeriod = from.MaPeriod;
            to.MaExitPulse = from.MaExitPulse;
            to.CloseThroughOffsetTicks = from.CloseThroughOffsetTicks;
            to.CloseThroughPulse = from.CloseThroughPulse;
            to.ShowProgramPartials = from.ShowProgramPartials;
            to.Partial1LevelPct = from.Partial1LevelPct;
            to.Partial2LevelPct = from.Partial2LevelPct;
            to.Partial1ClosePct = from.Partial1ClosePct;
            to.Partial2ClosePct = from.Partial2ClosePct;
            to.Partial1Done = from.Partial1Done;
            to.Partial2Done = from.Partial2Done;
            to.ProgramPartialRisk = from.ProgramPartialRisk;
            to.PartialLevelRev = from.PartialLevelRev;
        }

        private static string Format(TradeSetup setup)
        {
            if (setup == null)
                return string.Empty;
            return string.Join("|",
                "L=" + setup.LossLimitUsd.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "fx=" + (setup.UseFixedContracts ? "1" : "0"),
                "fq=" + setup.FixedContracts.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "E=" + FormatNum(setup.Entry),
                "S=" + FormatNum(setup.StopLoss),
                "T=" + FormatNum(setup.TakeProfit),
                "B=" + FormatNum(setup.BreakEven),
                "Z=" + FormatNum(setup.CloseThrough),
                "sE=" + (setup.ShowEntry ? "1" : "0"),
                "sS=" + (setup.ShowStop ? "1" : "0"),
                "sT=" + (setup.ShowTakeProfit ? "1" : "0"),
                "sB=" + (setup.ShowBreakEven ? "1" : "0"),
                "sZ=" + (setup.ShowCloseThrough ? "1" : "0"),
                "uE=" + (setup.UseEntryLine ? "1" : "0"),
                "cE=" + setup.EntryColorArgb.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "cS=" + setup.StopColorArgb.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "cT=" + setup.TakeProfitColorArgb.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "cB=" + setup.BreakEvenColorArgb.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "cZ=" + setup.CloseThroughColorArgb.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "w=" + setup.LineWidth.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "ls=" + setup.LineStyle.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "lk=" + (setup.StopLocked ? "1" : "0"),
                "lf=" + FormatNum(setup.LockedStopFloor),
                "lt=" + setup.LockedStopTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "dd=" + setup.DrawDirection.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "dg=" + (setup.Dragging ? "1" : "0"),
                "sc=" + (setup.ScalpingOn ? "1" : "0"),
                "so=" + setup.ScalpOffsetTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "mx=" + (setup.MaExitOn ? "1" : "0"),
                "mt=" + setup.MaType.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "mp=" + setup.MaPeriod.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "mq=" + setup.MaExitPulse.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "zo=" + setup.CloseThroughOffsetTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "zq=" + setup.CloseThroughPulse.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "pp=" + (setup.ShowProgramPartials ? "1" : "0"),
                "p1=" + setup.Partial1LevelPct.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "p2=" + setup.Partial2LevelPct.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "q1=" + setup.Partial1ClosePct.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "q2=" + setup.Partial2ClosePct.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "d1=" + (setup.Partial1Done ? "1" : "0"),
                "d2=" + (setup.Partial2Done ? "1" : "0"),
                "rk=" + setup.ProgramPartialRisk.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "pr=" + setup.PartialLevelRev.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static TradeSetup Parse(string payload)
        {
            var setup = new TradeSetup();
            if (string.IsNullOrEmpty(payload))
                return setup;

            foreach (string part in payload.Split('|'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                string key = part.Substring(0, eq);
                string value = part.Substring(eq + 1);
                switch (key)
                {
                    case "L":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double limit))
                            setup.LossLimitUsd = limit;
                        break;
                    case "fx":
                        setup.UseFixedContracts = value == "1";
                        break;
                    case "fq":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double fixedQty))
                            setup.FixedContracts = fixedQty;
                        break;
                    case "E":
                        setup.Entry = ParseNum(value);
                        break;
                    case "S":
                        setup.StopLoss = ParseNum(value);
                        break;
                    case "T":
                        setup.TakeProfit = ParseNum(value);
                        break;
                    case "B":
                        setup.BreakEven = ParseNum(value);
                        break;
                    case "Z":
                        setup.CloseThrough = ParseNum(value);
                        break;
                    case "sE":
                        setup.ShowEntry = value == "1";
                        break;
                    case "sS":
                        setup.ShowStop = value == "1";
                        break;
                    case "sT":
                        setup.ShowTakeProfit = value == "1";
                        break;
                    case "sB":
                        setup.ShowBreakEven = value == "1";
                        break;
                    case "sZ":
                        setup.ShowCloseThrough = value == "1";
                        break;
                    case "uE":
                        setup.UseEntryLine = value == "1";
                        break;
                    case "cE":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int ce))
                            setup.EntryColorArgb = ce;
                        break;
                    case "cS":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int cs))
                            setup.StopColorArgb = cs;
                        break;
                    case "cT":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int ct))
                            setup.TakeProfitColorArgb = ct;
                        break;
                    case "cB":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int cb))
                            setup.BreakEvenColorArgb = cb;
                        break;
                    case "cZ":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int cz))
                            setup.CloseThroughColorArgb = cz;
                        break;
                    case "w":
                        if (float.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float width))
                            setup.LineWidth = width;
                        break;
                    case "ls":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int style))
                            setup.LineStyle = style;
                        break;
                    case "lk":
                        setup.StopLocked = value == "1";
                        break;
                    case "lf":
                        setup.LockedStopFloor = ParseNum(value);
                        break;
                    case "lt":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double ticks))
                            setup.LockedStopTicks = ticks;
                        break;
                    case "dd":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int draw))
                            setup.DrawDirection = draw >= 0 ? 1 : -1;
                        break;
                    case "dg":
                        setup.Dragging = value == "1";
                        break;
                    case "sc":
                        setup.ScalpingOn = value == "1";
                        break;
                    case "so":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int scalpTicks))
                            setup.ScalpOffsetTicks = Math.Max(0, scalpTicks);
                        break;
                    case "mx":
                        setup.MaExitOn = value == "1";
                        break;
                    case "mt":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int maType))
                            setup.MaType = maType == 1 ? 1 : 0;
                        break;
                    case "mp":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int maPeriod))
                            setup.MaPeriod = Math.Max(2, maPeriod);
                        break;
                    case "mq":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int maPulse))
                            setup.MaExitPulse = Math.Max(0, maPulse);
                        break;
                    case "zo":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int zOff))
                            setup.CloseThroughOffsetTicks = Math.Max(0, zOff);
                        break;
                    case "zq":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int zPulse))
                            setup.CloseThroughPulse = Math.Max(0, zPulse);
                        break;
                    case "pp":
                        setup.ShowProgramPartials = value == "1";
                        break;
                    case "p1":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double p1))
                            setup.Partial1LevelPct = Math.Max(0, p1);
                        break;
                    case "p2":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double p2))
                            setup.Partial2LevelPct = Math.Max(0, p2);
                        break;
                    case "q1":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double q1))
                            setup.Partial1ClosePct = Math.Max(0, q1);
                        break;
                    case "q2":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double q2))
                            setup.Partial2ClosePct = Math.Max(0, q2);
                        break;
                    case "d1":
                        setup.Partial1Done = value == "1";
                        break;
                    case "d2":
                        setup.Partial2Done = value == "1";
                        break;
                    case "rk":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double risk))
                            setup.ProgramPartialRisk = Math.Max(0, risk);
                        break;
                    case "pr":
                        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int prev))
                            setup.PartialLevelRev = Math.Max(0, prev);
                        break;
                }
            }

            return setup;
        }

        private static string FormatNum(double? value)
        {
            return value.HasValue ? value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        }

        private static double? ParseNum(string value)
        {
            if (string.IsNullOrEmpty(value))
                return null;
            if (double.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double number))
                return number;
            return null;
        }

        private static int ToInt(object value)
        {
            if (value is int i)
                return i;
            if (value == null)
                return 0;
            int.TryParse(value.ToString(), out int parsed);
            return parsed;
        }
    }
}
