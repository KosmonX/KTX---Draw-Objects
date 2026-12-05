#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

// KTXRiskRect v1.3 [2026-12-04]: second Draw.KTXRiskRect overload with DateTime anchors (for KTXRiskRectAuto Trade mode). Nothing else changed.
// KTXRiskRect v1.2 [2026-12-04]: added Draw.KTXRiskRect(owner, tag, isAutoScale, startBarsAgo, entryY, endBarsAgo, stopY, ratio, riskDollars, profitBrush, stopBrush) so an indicator (KTXRiskRectAuto) can draw / update the rectangle. The hand-drawn tool is unchanged.
// KTXRiskRect v1.1 [2026-12-04]: the two areas now have their own colors, both user inputs: 'Profit area color' (default LimeGreen) for the entry-to-target box and 'Stop area color' (default OrangeRed) for the entry-to-stop box. Before, both boxes used one direction color. The Long / Short color inputs are gone (saved v1.0 colors are ignored). Nothing else changed.
// KTXRiskRect [v1.0 | 2026-12-04]: custom DRAWING TOOL, a rectangle with risk / reward logic.
//   Draw: click 1 = entry (price + start bar), click 2 = stop (price + right edge). The target box is drawn automatically at Entry +/- (risk x ratio), same width. Stop below entry = LONG (green), stop above entry = SHORT (red).
//   Edit: drag the entry or the stop handle (the target follows), or drag the boxes to move everything.
//   Labels: stop in ticks and $ per contract, contracts allowed for the account risk you set, target in R / ticks / $, direction + entry price.
//   Colors: green = long, red = short (gray only when entry = stop). Risk box and target box use the same direction color, the target box is the stronger fill.
//   Predator: a drawing tool cannot output plots. Add the companion indicator KTXRiskRectSignal (reads this tool from the chart): SetupDir 1 / -1 / 0, EntryPulse 1 / -1 / 0, plus the raw levels.
//   Install: NinjaScript Editor > New > Drawing Tool, name it KTXRiskRect, paste this whole file over everything. Namespace must stay NinjaTrader.NinjaScript.DrawingTools.
//   Not compiled by the author.
namespace NinjaTrader.NinjaScript.DrawingTools
{
    public class KTXRiskRect : DrawingTool
    {
        private const int cursorSensitivity = 15;
        private ChartAnchor editingAnchor;

        [Display(Name = "Entry", Order = 1)]
        public ChartAnchor StartAnchor { get; set; }
        [Display(Name = "Stop", Order = 2)]
        public ChartAnchor EndAnchor { get; set; }

        public override object Icon { get { return Icons.DrawRiskReward; } }
        public override IEnumerable<ChartAnchor> Anchors { get { return new[] { StartAnchor, EndAnchor }; } }

        // ---- values other scripts (KTXRiskRectSignal) read ----
        private double Rnd(double p) { return AttachedTo != null ? AttachedTo.Instrument.MasterInstrument.RoundToTickSize(p) : p; }
        [Browsable(false)][XmlIgnore] public double EntryPrice { get { return Rnd(StartAnchor.Price); } }
        [Browsable(false)][XmlIgnore] public double StopPrice { get { return Rnd(EndAnchor.Price); } }
        [Browsable(false)][XmlIgnore] public double TargetPrice { get { double e = EntryPrice, s = StopPrice; return Rnd(e + (e - s) * Ratio); } }

        [Range(0.1, 100.0)]
        [Display(Name = "Target ratio (R)", Description = "Target distance = risk x this number.", Order = 1, GroupName = "KTX Risk")]
        public double Ratio { get; set; }

        [Range(1, 1000000)]
        [Display(Name = "Account risk per trade ($)", Description = "Used for the contracts-allowed number.", Order = 2, GroupName = "KTX Risk")]
        public double RiskDollars { get; set; }

        [Display(Name = "Show labels", Order = 3, GroupName = "KTX Risk")]
        public bool ShowLabels { get; set; }

        [XmlIgnore][Display(Name = "Profit area color", Description = "The box between the entry and the target (long or short).", Order = 1, GroupName = "Colors")]
        public System.Windows.Media.Brush ProfitBrush { get; set; }
        [Browsable(false)] public string ProfitBrushSerialize { get { return Serialize.BrushToString(ProfitBrush); } set { ProfitBrush = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Stop area color", Description = "The box between the entry and the stop (long or short).", Order = 2, GroupName = "Colors")]
        public System.Windows.Media.Brush StopBrush { get; set; }
        [Browsable(false)] public string StopBrushSerialize { get { return Serialize.BrushToString(StopBrush); } set { StopBrush = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "No trade color (entry = stop)", Order = 3, GroupName = "Colors")]
        public System.Windows.Media.Brush NeutralBrush { get; set; }
        [Browsable(false)] public string NeutralBrushSerialize { get { return Serialize.BrushToString(NeutralBrush); } set { NeutralBrush = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Entry line color", Order = 4, GroupName = "Colors")]
        public System.Windows.Media.Brush EntryBrush { get; set; }
        [Browsable(false)] public string EntryBrushSerialize { get { return Serialize.BrushToString(EntryBrush); } set { EntryBrush = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Label color", Order = 5, GroupName = "Colors")]
        public System.Windows.Media.Brush TextBrush { get; set; }
        [Browsable(false)] public string TextBrushSerialize { get { return Serialize.BrushToString(TextBrush); } set { TextBrush = Serialize.StringToBrush(value); } }

        [Range(1, 100)][Display(Name = "Risk box opacity (%)", Order = 6, GroupName = "Colors")]
        public int RiskOpacity { get; set; }

        [Range(1, 100)][Display(Name = "Target box opacity (%)", Order = 7, GroupName = "Colors")]
        public int TargetOpacity { get; set; }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "[v1.3 | 2026-12-04] Rectangle with risk / reward: click the entry, click the stop, the target box is drawn automatically.";
                Name = "KTX Risk Rectangle";
                Ratio = 2.0; RiskDollars = 250; ShowLabels = true;
                ProfitBrush = Brushes.LimeGreen; StopBrush = Brushes.OrangeRed; NeutralBrush = Brushes.Gray;
                EntryBrush = Brushes.White; TextBrush = Brushes.White;
                RiskOpacity = 15; TargetOpacity = 30;
                StartAnchor = new ChartAnchor { IsEditing = true, DrawingTool = this, DisplayName = "Entry" };
                EndAnchor = new ChartAnchor { IsEditing = true, DrawingTool = this, DisplayName = "Stop" };
            }
            else if (State == State.Terminated)
                Dispose();
        }

        public override Cursor GetCursor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
        {
            switch (DrawingState)
            {
                case DrawingState.Building: return Cursors.Pen;
                case DrawingState.Moving: return IsLocked ? Cursors.No : Cursors.SizeAll;
                case DrawingState.Editing: return IsLocked ? Cursors.No : Cursors.SizeNWSE;
                default:
                    ChartAnchor closest = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
                    if (closest != null) return IsLocked ? Cursors.Arrow : Cursors.SizeNWSE;

                    Point ps = StartAnchor.GetPoint(chartControl, chartPanel, chartScale);
                    Point pe = EndAnchor.GetPoint(chartControl, chartPanel, chartScale);
                    double x0 = Math.Min(ps.X, pe.X), x1 = Math.Max(ps.X, pe.X);
                    double yE = chartScale.GetYByValue(EntryPrice), yS = chartScale.GetYByValue(StopPrice), yT = chartScale.GetYByValue(TargetPrice);
                    double y0 = Math.Min(yE, Math.Min(yS, yT)), y1 = Math.Max(yE, Math.Max(yS, yT));
                    if (point.X >= x0 && point.X <= x1 && point.Y >= y0 && point.Y <= y1)
                        return IsLocked ? Cursors.Arrow : Cursors.SizeAll;
                    return null;
            }
        }

        public override Point[] GetSelectionPoints(ChartControl chartControl, ChartScale chartScale)
        {
            ChartPanel chartPanel = chartControl.ChartPanels[chartScale.PanelIndex];
            return new[] { StartAnchor.GetPoint(chartControl, chartPanel, chartScale), EndAnchor.GetPoint(chartControl, chartPanel, chartScale) };
        }

        public override bool IsVisibleOnChart(ChartControl chartControl, ChartScale chartScale, DateTime firstTimeOnChart, DateTime lastTimeOnChart)
        {
            if (DrawingState == DrawingState.Building) return true;
            DateTime a = StartAnchor.Time < EndAnchor.Time ? StartAnchor.Time : EndAnchor.Time;
            DateTime b = StartAnchor.Time < EndAnchor.Time ? EndAnchor.Time : StartAnchor.Time;
            return a <= lastTimeOnChart && b >= firstTimeOnChart;
        }

        public override void OnCalculateMinMax()
        {
            MinValue = double.MaxValue;
            MaxValue = double.MinValue;
            if (!IsVisible) return;
            if (Anchors.Any(a => !a.IsEditing))
            {
                double e = EntryPrice, s = StopPrice, t = TargetPrice;
                MinValue = Math.Min(e, Math.Min(s, t));
                MaxValue = Math.Max(e, Math.Max(s, t));
            }
        }

        public override void OnMouseDown(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
        {
            switch (DrawingState)
            {
                case DrawingState.Building:
                    if (StartAnchor.IsEditing)
                    {
                        dataPoint.CopyDataValues(StartAnchor);
                        dataPoint.CopyDataValues(EndAnchor);
                        StartAnchor.IsEditing = false;
                    }
                    else if (EndAnchor.IsEditing)
                    {
                        dataPoint.CopyDataValues(EndAnchor);
                        EndAnchor.IsEditing = false;
                    }
                    if (!StartAnchor.IsEditing && !EndAnchor.IsEditing)
                    {
                        DrawingState = DrawingState.Normal;
                        IsSelected = false;
                    }
                    break;
                case DrawingState.Normal:
                    Point point = dataPoint.GetPoint(chartControl, chartPanel, chartScale);
                    editingAnchor = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
                    if (editingAnchor != null)
                    {
                        editingAnchor.IsEditing = true;
                        DrawingState = DrawingState.Editing;
                    }
                    else if (GetCursor(chartControl, chartPanel, chartScale, point) == null)
                        IsSelected = false;
                    else
                        DrawingState = DrawingState.Moving;
                    break;
            }
        }

        public override void OnMouseMove(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
        {
            if (IsLocked && DrawingState != DrawingState.Building || !IsVisible) return;

            if (DrawingState == DrawingState.Building)
            {
                if (StartAnchor.IsEditing) dataPoint.CopyDataValues(StartAnchor);
                else if (EndAnchor.IsEditing) dataPoint.CopyDataValues(EndAnchor);
            }
            else if (DrawingState == DrawingState.Editing && editingAnchor != null)
                dataPoint.CopyDataValues(editingAnchor);
            else if (DrawingState == DrawingState.Moving)
                foreach (ChartAnchor anchor in Anchors)
                    anchor.MoveAnchor(InitialMouseDownAnchor, dataPoint, chartControl, chartPanel, chartScale, this);
        }

        public override void OnMouseUp(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
        {
            if (DrawingState == DrawingState.Building) return;
            if (DrawingState == DrawingState.Editing || DrawingState == DrawingState.Moving)
                DrawingState = DrawingState.Normal;
            if (editingAnchor != null) editingAnchor.IsEditing = false;
            editingAnchor = null;
        }

        private void Label(SharpDX.DirectWrite.TextFormat tf, SharpDX.Direct2D1.Brush brush, string text, float x, float y)
        {
            using (SharpDX.DirectWrite.TextLayout tl = new SharpDX.DirectWrite.TextLayout(NinjaTrader.Core.Globals.DirectWriteFactory, text, tf, 600f, tf.FontSize + 6f))
                RenderTarget.DrawTextLayout(new SharpDX.Vector2(x, y), tl, brush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
        }

        public override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            if (!IsVisible) return;
            if (StartAnchor.IsEditing && EndAnchor.IsEditing) return;

            ChartPanel chartPanel = chartControl.ChartPanels[PanelIndex];
            Point ps = StartAnchor.GetPoint(chartControl, chartPanel, chartScale);
            Point pe = EndAnchor.GetPoint(chartControl, chartPanel, chartScale);
            double entry = EntryPrice, stop = StopPrice, target = TargetPrice;
            float xL = (float)Math.Min(ps.X, pe.X), xR = (float)Math.Max(ps.X, pe.X);
            if (xR - xL < 2f) xR = xL + 2f;
            float yE = chartScale.GetYByValue(entry), yS = chartScale.GetYByValue(stop), yT = chartScale.GetYByValue(target);
            bool flat = entry == stop;
            bool isLong = entry > stop;
            System.Windows.Media.Brush stopCol = flat ? NeutralBrush : StopBrush;
            System.Windows.Media.Brush profCol = flat ? NeutralBrush : ProfitBrush;

            RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;
            using (SharpDX.Direct2D1.Brush fillRisk = stopCol.ToDxBrush(RenderTarget))
            using (SharpDX.Direct2D1.Brush fillTgt = profCol.ToDxBrush(RenderTarget))
            using (SharpDX.Direct2D1.Brush lineRisk = stopCol.ToDxBrush(RenderTarget))
            using (SharpDX.Direct2D1.Brush lineTgt = profCol.ToDxBrush(RenderTarget))
            using (SharpDX.Direct2D1.Brush entryB = EntryBrush.ToDxBrush(RenderTarget))
            using (SharpDX.Direct2D1.Brush textB = TextBrush.ToDxBrush(RenderTarget))
            {
                fillRisk.Opacity = RiskOpacity / 100f;
                fillTgt.Opacity = TargetOpacity / 100f;
                SharpDX.Direct2D1.Brush fr = IsInHitTest ? chartControl.SelectionBrush : fillRisk;
                SharpDX.Direct2D1.Brush ft = IsInHitTest ? chartControl.SelectionBrush : fillTgt;
                SharpDX.Direct2D1.Brush lbr = IsInHitTest ? chartControl.SelectionBrush : lineRisk;
                SharpDX.Direct2D1.Brush lbt = IsInHitTest ? chartControl.SelectionBrush : lineTgt;
                SharpDX.Direct2D1.Brush eb = IsInHitTest ? chartControl.SelectionBrush : entryB;

                if (!flat)
                {
                    SharpDX.RectangleF rr = new SharpDX.RectangleF(xL, Math.Min(yE, yS), xR - xL, Math.Abs(yS - yE));
                    SharpDX.RectangleF rt = new SharpDX.RectangleF(xL, Math.Min(yE, yT), xR - xL, Math.Abs(yT - yE));
                    RenderTarget.FillRectangle(rr, fr);
                    RenderTarget.FillRectangle(rt, ft);
                    RenderTarget.DrawRectangle(rr, lbr, 1f);
                    RenderTarget.DrawRectangle(rt, lbt, 1f);
                }
                RenderTarget.DrawLine(new SharpDX.Vector2(xL, yE), new SharpDX.Vector2(xR, yE), eb, 2f);

                if (ShowLabels && !flat && AttachedTo != null)
                {
                    double tick = AttachedTo.Instrument.MasterInstrument.TickSize;
                    double pv = AttachedTo.Instrument.MasterInstrument.PointValue;
                    double riskPts = Math.Abs(entry - stop), tgtPts = Math.Abs(target - entry);
                    double riskUsd = riskPts * pv;
                    int contracts = riskUsd > 0 ? (int)Math.Floor(RiskDollars / riskUsd) : 0;
                    SimpleFont wpfFont = chartControl.Properties.LabelFont ?? new SimpleFont();
                    using (SharpDX.DirectWrite.TextFormat tf = wpfFont.ToDirectWriteTextFormat())
                    {
                        tf.TextAlignment = SharpDX.DirectWrite.TextAlignment.Leading;
                        tf.WordWrapping = SharpDX.DirectWrite.WordWrapping.NoWrap;
                        float lh = tf.FontSize + 4f;
                        Label(tf, textB, string.Format("{0}  {1}", isLong ? "LONG" : "SHORT", entry), xL + 4f, isLong ? yE + 2f : yE - lh);
                        Label(tf, textB, string.Format("Stop {0:F0}t  ${1:F0}/ct  ->  {2} ct for ${3:F0}", riskPts / tick, riskUsd, contracts, RiskDollars), xL + 4f, isLong ? yS - lh : yS + 2f);
                        Label(tf, textB, string.Format("Target {0:0.##}R  {1:F0}t  ${2:F0}/ct", Ratio, tgtPts / tick, tgtPts * pv), xL + 4f, isLong ? yT + 2f : yT - lh);
                    }
                }
            }
        }
    }
    public static partial class Draw
    {
        /// <summary>Draws (or updates, same tag) a KTXRiskRect from a script. Entry at startBarsAgo / entryY, stop at endBarsAgo / stopY, target drawn automatically at ratio.</summary>
        public static KTXRiskRect KTXRiskRect(NinjaScriptBase owner, string tag, bool isAutoScale,
            int startBarsAgo, double entryY, int endBarsAgo, double stopY,
            double ratio, double riskDollars, System.Windows.Media.Brush profitBrush, System.Windows.Media.Brush stopBrush)
        {
            if (owner == null)
                throw new ArgumentException("owner");

            KTXRiskRect tool = DrawingTool.GetByTagOrNew(owner, typeof(KTXRiskRect), tag, null) as KTXRiskRect;
            if (tool == null)
                return null;

            DrawingTool.SetDrawingToolCommonValues(tool, tag, isAutoScale, owner, false);

            ChartAnchor entryAnchor = DrawingTool.CreateChartAnchor(owner, startBarsAgo, NinjaTrader.Core.Globals.MinDate, entryY);
            ChartAnchor stopAnchor = DrawingTool.CreateChartAnchor(owner, endBarsAgo, NinjaTrader.Core.Globals.MinDate, stopY);
            entryAnchor.CopyDataValues(tool.StartAnchor);
            stopAnchor.CopyDataValues(tool.EndAnchor);
            tool.StartAnchor.IsEditing = false;
            tool.EndAnchor.IsEditing = false;
            tool.Ratio = ratio;
            tool.RiskDollars = riskDollars;
            if (profitBrush != null) tool.ProfitBrush = profitBrush;
            if (stopBrush != null) tool.StopBrush = stopBrush;
            tool.SetState(State.Active);
            return tool;
        }

        /// <summary>Same as above with time anchors (used by KTXRiskRectAuto in Trade mode).</summary>
        public static KTXRiskRect KTXRiskRect(NinjaScriptBase owner, string tag, bool isAutoScale,
            DateTime startTime, double entryY, DateTime endTime, double stopY,
            double ratio, double riskDollars, System.Windows.Media.Brush profitBrush, System.Windows.Media.Brush stopBrush)
        {
            if (owner == null)
                throw new ArgumentException("owner");

            KTXRiskRect tool = DrawingTool.GetByTagOrNew(owner, typeof(KTXRiskRect), tag, null) as KTXRiskRect;
            if (tool == null)
                return null;

            DrawingTool.SetDrawingToolCommonValues(tool, tag, isAutoScale, owner, false);

            ChartAnchor entryAnchor = DrawingTool.CreateChartAnchor(owner, int.MinValue, startTime, entryY);
            ChartAnchor stopAnchor = DrawingTool.CreateChartAnchor(owner, int.MinValue, endTime, stopY);
            entryAnchor.CopyDataValues(tool.StartAnchor);
            stopAnchor.CopyDataValues(tool.EndAnchor);
            tool.StartAnchor.IsEditing = false;
            tool.EndAnchor.IsEditing = false;
            tool.Ratio = ratio;
            tool.RiskDollars = riskDollars;
            if (profitBrush != null) tool.ProfitBrush = profitBrush;
            if (stopBrush != null) tool.StopBrush = stopBrush;
            tool.SetState(State.Active);
            return tool;
        }
    }
}