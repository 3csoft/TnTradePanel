using TradingPlatform.BusinessLayer;

namespace TNTradePanel.Shared
{
    public sealed class PositionSizeResult
    {
        public bool Ok;
        public string Error;
        public double Quantity;
        public int SlTicks;
        public double TickCost;
        public double RiskPerContract;
        public double RewardRisk;
    }

    public static class PositionSizing
    {
        public static PositionSizeResult Calculate(Symbol symbol, TradeSetup setup)
        {
            var result = new PositionSizeResult();
            if (symbol == null)
            {
                result.Error = "No linked symbol.";
                return result;
            }

            if (setup == null)
            {
                result.Error = "SL line required.";
                return result;
            }

            bool fixedQty = setup.UseFixedContracts;
            if (fixedQty && setup.FixedContracts <= 0)
            {
                result.Error = "Fixed contracts must be positive.";
                return result;
            }

            if (!fixedQty && setup.LossLimitUsd <= 0)
            {
                result.Error = "Risk amount must be positive.";
                return result;
            }

            if (!setup.StopLoss.HasValue)
            {
                result.Error = "SL line required.";
                return result;
            }

            if (setup.UseEntryLine && setup.ShowEntry && !setup.HasEntryAndStop)
            {
                result.Error = "Entry and SL required.";
                return result;
            }

            double tickSize = symbol.TickSize;
            if (tickSize <= 0)
            {
                result.Error = "Invalid TickSize.";
                return result;
            }

            int direction = InferDirection(symbol, setup);
            if (direction == 0)
            {
                result.Error = "SL/TP direction unclear.";
                return result;
            }

            double entry = setup.HasEntryLine
                ? setup.Entry.Value
                : MarketEntry(symbol, direction);
            double stop = setup.StopLoss.Value;
            double distance = Math.Abs(entry - stop);
            int slTicks = (int)Math.Round(distance / tickSize);
            if (slTicks <= 0)
            {
                result.Error = "SL is too close to Entry.";
                return result;
            }

            double tickCost;
            try
            {
                tickCost = symbol.GetTickCost(entry);
            }
            catch (Exception ex)
            {
                result.Error = "TickCost error: " + ex.Message;
                return result;
            }

            if (tickCost <= 0 || double.IsNaN(tickCost) || double.IsInfinity(tickCost))
            {
                result.Error = "Invalid TickCost.";
                return result;
            }

            double riskPerContract = slTicks * tickCost;
            double lotStep = symbol.LotStep > 0 ? symbol.LotStep : 1.0;
            double quantity;
            if (fixedQty)
            {
                quantity = Math.Floor((setup.FixedContracts + lotStep * 1e-9) / lotStep) * lotStep;
            }
            else
            {
                double raw = setup.LossLimitUsd / riskPerContract;
                quantity = Math.Floor(raw / lotStep) * lotStep;
            }

            if (symbol.MaxLot > 0 && quantity > symbol.MaxLot)
                quantity = Math.Floor(symbol.MaxLot / lotStep) * lotStep;

            if (quantity <= 0 || (symbol.MinLot > 0 && quantity < symbol.MinLot))
            {
                result.Error = fixedQty
                    ? "Fixed contracts are below the minimum lot."
                    : (quantity <= 0
                        ? "Quantity: 0. Raise the risk amount or tighten SL."
                        : "Limit yields 0 contracts (risk would exceed MinLot).");
                result.SlTicks = slTicks;
                result.TickCost = tickCost;
                result.RiskPerContract = riskPerContract;
                return result;
            }

            if (setup.TakeProfit.HasValue && setup.ShowTakeProfit)
                result.RewardRisk = Math.Abs(setup.TakeProfit.Value - entry) / distance;

            result.SlTicks = slTicks;
            result.TickCost = tickCost;
            result.RiskPerContract = riskPerContract;
            result.Quantity = quantity;
            result.Ok = true;
            return result;
        }

        /// <summary>
        /// Signed P/L at the SL level (long: stop−entry, short: entry−stop), qty × tick cost.
        /// </summary>
        public static double? EstimateStopUsd(Symbol symbol, double entry, double stop, double quantity, int direction)
        {
            if (symbol == null || quantity <= 0 || direction == 0)
                return null;
            double tick = symbol.TickSize;
            if (tick <= 0)
                return null;
            double tickCost;
            try
            {
                tickCost = symbol.GetTickCost(entry);
            }
            catch
            {
                return null;
            }

            if (tickCost <= 0 || double.IsNaN(tickCost) || double.IsInfinity(tickCost))
                return null;

            double ticks = (stop - entry) / tick;
            if (direction < 0)
                ticks = -ticks;
            return ticks * tickCost * quantity;
        }

        /// <summary>
        /// Partial size rounded up to the lot step. 1 contract × 50% is 1.
        /// Zero when there is nothing open or the percent is off.
        /// </summary>
        public static double CeilPartialQuantity(Symbol symbol, double quantity, double closePct)
        {
            if (quantity <= 0 || closePct <= 0)
                return 0;

            double lotStep = symbol != null && symbol.LotStep > 0 ? symbol.LotStep : 1.0;
            double raw = quantity * (closePct / 100.0);
            double closeQty = Math.Ceiling(raw / lotStep - 1e-9) * lotStep;
            if (closeQty < lotStep)
                closeQty = lotStep;
            if (closeQty > quantity)
                closeQty = quantity;
            return closeQty;
        }

        public static int InferDirection(Symbol symbol, TradeSetup setup)
        {
            if (setup == null)
                return 0;
            if (setup.HasEntryLine && setup.HasEntryAndStop)
                return setup.Direction;
            if (setup.StopLoss.HasValue && setup.TakeProfit.HasValue && setup.StopLoss.Value != setup.TakeProfit.Value)
                return setup.StopLoss.Value < setup.TakeProfit.Value ? 1 : -1;

            double last = 0;
            try
            {
                if (symbol != null)
                {
                    if (symbol.Last > 0)
                        last = symbol.Last;
                    else if (symbol.Bid > 0)
                        last = symbol.Bid;
                }
            }
            catch
            {
            }

            if (setup.StopLoss.HasValue && last > 0)
                return setup.StopLoss.Value < last ? 1 : -1;
            return 0;
        }

        public static double MarketEntry(Symbol symbol, int direction)
        {
            if (symbol == null)
                return 0;
            try
            {
                if (direction > 0 && symbol.Ask > 0)
                    return symbol.Ask;
                if (direction < 0 && symbol.Bid > 0)
                    return symbol.Bid;
                if (symbol.Last > 0)
                    return symbol.Last;
            }
            catch
            {
            }

            return symbol.Last;
        }

        /// <summary>
        /// Furthest stop still inside the lock. Long: lowest price. Short: highest.
        /// Uses the stop captured at the last entry and the tick distance from average entry; the tighter one wins.
        /// </summary>
        public static double? WidestLockedStop(Symbol symbol, double averageEntry, int direction, double lockedTicks, double? lockedFloor)
        {
            if (direction == 0)
                return null;

            double tick = symbol != null && symbol.TickSize > 0 ? symbol.TickSize : 0.25;
            double? fromTicks = null;
            if (lockedTicks > 0 && averageEntry > 0)
            {
                double raw = direction > 0
                    ? averageEntry - lockedTicks * tick
                    : averageEntry + lockedTicks * tick;
                fromTicks = RoundToTick(symbol, raw);
            }

            double? fromFloor = lockedFloor.HasValue ? RoundToTick(symbol, lockedFloor.Value) : (double?)null;
            if (fromTicks.HasValue && fromFloor.HasValue)
                return direction > 0 ? Math.Max(fromTicks.Value, fromFloor.Value) : Math.Min(fromTicks.Value, fromFloor.Value);
            return fromTicks ?? fromFloor;
        }

        public static double RoundToTick(Symbol symbol, double price)
        {
            if (symbol == null)
                return price;

            double tickSize = symbol.TickSize;
            if (tickSize <= 0)
                return price;

            return Math.Round(price / tickSize) * tickSize;
        }

        /// <summary>
        /// Side used when a fixed-size loss cap measures stop distance.
        /// An open position wins; otherwise the stop's side of the entry line or the market.
        /// </summary>
        public static int FixedLossDirection(TradeSetup setup, int positionDirection, double stop, double market, double tick)
        {
            if (positionDirection != 0)
                return positionDirection;
            if (tick <= 0)
                tick = 0.25;
            if (setup != null && setup.HasEntryLine && Math.Abs(stop - setup.Entry.Value) >= tick * 0.5)
                return stop < setup.Entry.Value ? 1 : -1;
            if (market > 0 && Math.Abs(stop - market) >= tick * 0.5)
                return stop < market ? 1 : -1;
            return setup != null && setup.DrawDirection < 0 ? -1 : 1;
        }

        /// <summary>
        /// Price the fixed-size loss cap is measured from.
        /// Entry line when it is on the chart; otherwise the live market for that side.
        /// </summary>
        public static double FixedLossAnchor(Symbol symbol, TradeSetup setup, int direction, double marketFallback)
        {
            if (setup != null && setup.HasEntryLine)
                return setup.Entry.Value;
            double market = MarketEntry(symbol, direction);
            return market > 0 ? market : marketFallback;
        }

        /// <summary>
        /// Furthest stop whose loss at <paramref name="fixedContracts"/> is still within
        /// <paramref name="lossLimitUsd"/>. Long: lowest price. Short: highest.
        /// Null when the cap does not apply. At least one tick, so the stop stays off the anchor.
        /// </summary>
        public static double? WidestFixedLossStop(Symbol symbol, double anchor, int direction, double fixedContracts, double lossLimitUsd)
        {
            if (symbol == null || direction == 0 || anchor <= 0 || fixedContracts <= 0 || lossLimitUsd <= 0)
                return null;

            double tick = symbol.TickSize;
            if (tick <= 0)
                return null;

            anchor = RoundToTick(symbol, anchor);
            if (anchor <= 0)
                return null;

            double tickCost;
            try
            {
                tickCost = symbol.GetTickCost(anchor);
            }
            catch
            {
                return null;
            }

            if (tickCost <= 0 || double.IsNaN(tickCost) || double.IsInfinity(tickCost))
                return null;

            double lotStep = symbol.LotStep > 0 ? symbol.LotStep : 1.0;
            double quantity = Math.Floor((fixedContracts + lotStep * 1e-9) / lotStep) * lotStep;
            if (symbol.MaxLot > 0 && quantity > symbol.MaxLot)
                quantity = Math.Floor(symbol.MaxLot / lotStep) * lotStep;
            if (quantity <= 0)
                return null;

            double perTick = quantity * tickCost;
            if (perTick <= 0 || double.IsNaN(perTick) || double.IsInfinity(perTick))
                return null;

            int maxTicks = (int)Math.Floor(lossLimitUsd / perTick + 1e-6);
            if (maxTicks < 1)
                maxTicks = 1;

            double raw = direction > 0
                ? anchor - maxTicks * tick
                : anchor + maxTicks * tick;
            return RoundToTick(symbol, raw);
        }

        /// <summary>
        /// In fixed-size mode, pull <paramref name="stop"/> in so the loss from <paramref name="anchor"/>
        /// stays within the setup's loss limit. A tighter stop is left where it is.
        /// The pull stops one tick short of <paramref name="market"/> so the adjustment itself cannot flatten.
        /// </summary>
        public static double ClampStopToFixedLoss(Symbol symbol, TradeSetup setup, double stop, double anchor, int direction, double market = 0)
        {
            if (setup == null || !setup.UseFixedContracts)
                return stop;

            double? widest = WidestFixedLossStop(symbol, anchor, direction, setup.FixedContracts, setup.LossLimitUsd);
            if (!widest.HasValue)
                return stop;

            double capped = stop;
            if (direction > 0 && stop < widest.Value)
                capped = widest.Value;
            else if (direction < 0 && stop > widest.Value)
                capped = widest.Value;

            if (capped == stop || market <= 0 || direction == 0)
                return capped;

            double tick = symbol != null && symbol.TickSize > 0 ? symbol.TickSize : 0.25;
            double beyond = RoundToTick(symbol, direction > 0 ? market - tick : market + tick);
            if (direction > 0 && capped > beyond)
                capped = beyond;
            else if (direction < 0 && capped < beyond)
                capped = beyond;

            // The market guard must not widen a stop the user already placed tighter.
            if (direction > 0 && capped < stop)
                return stop;
            if (direction < 0 && capped > stop)
                return stop;
            return capped;
        }
    }
}
