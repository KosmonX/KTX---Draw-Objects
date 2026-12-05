//
// KtxContinuationZoneShape.cs
// Combined ShapeBase (Zone) + RiskReward (Levels) drawing tool.
//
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
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

namespace NinjaTrader.NinjaScript.DrawingTools
{
	public class KtxContinuationZoneShape : DrawingTool
	{
		private const int		cursorSensitivity	= 15;
		private ChartAnchor		editingAnchor;
		private double			ratio				= 2;
		private bool			needsRatioUpdate	= true;

		// ------------------------------------------------------------------
		// GEOMETRY
		// ------------------------------------------------------------------
		[Display(Order = 1)] public ChartAnchor ZoneStartAnchor { get; set; }
		[Display(Order = 2)] public ChartAnchor ZoneEndAnchor   { get; set; }
		[Display(Order = 3)] public ChartAnchor EntryAnchor     { get; set; }
		[Display(Order = 4)] public ChartAnchor RiskAnchor      { get; set; }   // Stop
		[Browsable(false)]   public ChartAnchor RewardAnchor    { get; set; }   // Target

		public override object Icon => Icons.DrawRiskReward;

		// ------------------------------------------------------------------
		// SIGNALS (+1 Long, -1 Short)
		// ------------------------------------------------------------------
		[Browsable(false)] [XmlIgnore] public int EntrySignal        { get; private set; }
		[Browsable(false)] [XmlIgnore] public int FilterSignal       { get; private set; }
		[Browsable(false)] [XmlIgnore] public int StopLossSignal     { get; private set; }
		[Browsable(false)] [XmlIgnore] public int ProfitTargetSignal { get; private set; }

		// ------------------------------------------------------------------
		// VISUALS
		// ------------------------------------------------------------------
		[XmlIgnore] public Brush LongAreaBrush  { get; set; }  // Green
		[XmlIgnore] public Brush ShortAreaBrush { get; set; }  // Red
		
		[Range(0, 100)] public int AreaOpacity { get; set; }

		public Stroke OutlineStroke { get; set; }
		public Stroke AnchorLineStroke { get; set; }
		public Stroke EntryLineStroke { get; set; }
		public Stroke StopLineStroke { get; set; }
		public Stroke TargetLineStroke { get; set; }
		
		public bool IsExtendedLinesLeft { get; set; }
		public bool IsExtendedLinesRight { get; set; }
		
		public TextLocation TextAlignment { get; set; }
		public ValueUnit DisplayUnit { get; set; }

		[Range(0, double.MaxValue)]
		public double Ratio
		{
			get => ratio;
			set
			{
				if (ratio.ApproxCompare(value) == 0) return;
				ratio = value;
				needsRatioUpdate = true;
			}
		}

		[Browsable(false)]
		private bool DrawTarget => RiskAnchor is { IsEditing: false } || RewardAnchor is { IsEditing: false };

		public override IEnumerable<ChartAnchor> Anchors =>
			new[] { ZoneStartAnchor, ZoneEndAnchor, EntryAnchor, RiskAnchor, RewardAnchor };

		public override bool SupportsAlerts => true;

		// ------------------------------------------------------------------
		// SIGNAL LOGIC
		// ------------------------------------------------------------------
		private void RecomputeSignals()
		{
			if (EntryAnchor == null || RiskAnchor == null || RewardAnchor == null) return;

			// If Target is above Entry, it's a Long (+1). If below, it's a Short (-1).
			int dir = RewardAnchor.Price > EntryAnchor.Price ? +1 : -1;

			EntrySignal        = dir;
			FilterSignal       = dir;
			StopLossSignal     = dir;
			ProfitTargetSignal = dir;
		}

		// ------------------------------------------------------------------
		// RISK / REWARD MATH
		// ------------------------------------------------------------------
		private void SetReward()
		{
			if (EntryAnchor == null || RiskAnchor == null || RewardAnchor == null) return;
			double risk = Math.Abs(EntryAnchor.Price - RiskAnchor.Price);
			double reward = risk * Ratio;
			bool isLong = RewardAnchor.Price >= EntryAnchor.Price || RiskAnchor.Price < EntryAnchor.Price;
			
			if (EntryAnchor.Price == RiskAnchor.Price && EntryAnchor.Price == RewardAnchor.Price) isLong = true;

			RewardAnchor.Price     = isLong ? EntryAnchor.Price + reward : EntryAnchor.Price - reward;
			RewardAnchor.Time      = EntryAnchor.Time;
			RewardAnchor.SlotIndex = EntryAnchor.SlotIndex;
			needsRatioUpdate       = false;
		}

		private void SetRisk()
		{
			if (EntryAnchor == null || RewardAnchor == null || RiskAnchor == null || Ratio.ApproxCompare(0) == 0) return;
			double reward = Math.Abs(RewardAnchor.Price - EntryAnchor.Price);
			double risk = reward / Ratio;
			bool isLong = RewardAnchor.Price > EntryAnchor.Price;

			RiskAnchor.Price = isLong ? EntryAnchor.Price - risk : EntryAnchor.Price + risk;
		}

		// ------------------------------------------------------------------
		// INTERACTION OVERRIDES
		// ------------------------------------------------------------------
		public override Cursor GetCursor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			switch (DrawingState)
			{
				case DrawingState.Building: return Cursors.Pen;
				case DrawingState.Moving:   return IsLocked ? Cursors.No : Cursors.SizeAll;
				case DrawingState.Editing:  return IsLocked ? Cursors.No : Cursors.SizeNWSE;
				default:
					ChartAnchor closest = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
					if (closest != null) return IsLocked ? Cursors.Arrow : Cursors.SizeNWSE;
					return null;
			}
		}

		public override Point[] GetSelectionPoints(ChartControl chartControl, ChartScale chartScale)
		{
			ChartPanel cp = chartControl.ChartPanels[chartScale.PanelIndex];
			var pts = new List<Point>
			{
				ZoneStartAnchor.GetPoint(chartControl, cp, chartScale),
				ZoneEndAnchor.GetPoint(chartControl, cp, chartScale),
				EntryAnchor.GetPoint(chartControl, cp, chartScale),
				RiskAnchor.GetPoint(chartControl, cp, chartScale),
			};
			if (DrawTarget) pts.Add(RewardAnchor.GetPoint(chartControl, cp, chartScale));
			return pts.ToArray();
		}

		public override void OnCalculateMinMax()
		{
			MinValue = double.MaxValue;
			MaxValue = double.MinValue;
			if (!IsVisible) return;
			if (Anchors.Any(a => !a.IsEditing))
				foreach (ChartAnchor anchor in Anchors)
				{
					MinValue = Math.Min(anchor.Price, MinValue);
					MaxValue = Math.Max(anchor.Price, MaxValue);
				}
		}

		public override void OnMouseDown(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			switch (DrawingState)
			{
				case DrawingState.Building:
					if (ZoneStartAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(ZoneStartAnchor);
						ZoneStartAnchor.IsEditing = false;
					}
					if (ZoneEndAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(ZoneEndAnchor);
						ZoneEndAnchor.IsEditing = false;

						// Auto-generate Entry, Stop, Target based on the drawn rectangle
						double minPrice = Math.Min(ZoneStartAnchor.Price, ZoneEndAnchor.Price);
						double maxPrice = Math.Max(ZoneStartAnchor.Price, ZoneEndAnchor.Price);
						double midPrice = (minPrice + maxPrice) / 2.0;

						EntryAnchor.Price = midPrice;
						EntryAnchor.Time = ZoneEndAnchor.Time;
						EntryAnchor.IsEditing = false;

						RiskAnchor.Price = minPrice;
						RiskAnchor.Time = ZoneEndAnchor.Time;
						RiskAnchor.IsEditing = false;

						RewardAnchor.Price = maxPrice;
						RewardAnchor.Time = ZoneEndAnchor.Time;
						RewardAnchor.IsEditing = false;

						DrawingState = DrawingState.Normal;
						IsSelected = false;
						RecomputeSignals();
					}
					break;
				case DrawingState.Normal:
					Point pt = dataPoint.GetPoint(chartControl, chartPanel, chartScale);
					editingAnchor = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, pt);
					if (editingAnchor != null) { editingAnchor.IsEditing = true; DrawingState = DrawingState.Editing; }
					else if (GetCursor(chartControl, chartPanel, chartScale, pt) == null) IsSelected = false;
					else DrawingState = DrawingState.Moving;
					break;
			}
		}

		public override void OnMouseMove(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (IsLocked && DrawingState != DrawingState.Building || !IsVisible) return;

			if (DrawingState == DrawingState.Building)
			{
				if (ZoneStartAnchor.IsEditing)    dataPoint.CopyDataValues(ZoneStartAnchor);
				else if (ZoneEndAnchor.IsEditing) dataPoint.CopyDataValues(ZoneEndAnchor);
			}
			else if (DrawingState == DrawingState.Editing && editingAnchor != null)
			{
				dataPoint.CopyDataValues(editingAnchor);
				if (editingAnchor != EntryAnchor)
				{
					if (editingAnchor != RewardAnchor && Ratio.ApproxCompare(0) != 0) SetReward();
					else if (Ratio.ApproxCompare(0) != 0) SetRisk();
				}
			}
			else if (DrawingState == DrawingState.Moving)
				foreach (ChartAnchor anchor in Anchors)
					anchor.MoveAnchor(InitialMouseDownAnchor, dataPoint, chartControl, chartPanel, chartScale, this);

			RecomputeSignals();
		}

		public override void OnMouseUp(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (DrawingState == DrawingState.Building) return;
			if (DrawingState == DrawingState.Editing || DrawingState == DrawingState.Moving)
				DrawingState = DrawingState.Normal;
			if (editingAnchor != null)
			{
				if (editingAnchor == EntryAnchor)
				{
					SetReward();
					if (Ratio.ApproxCompare(0) != 0) SetRisk();
				}
				editingAnchor.IsEditing = false;
			}
			editingAnchor = null;
			RecomputeSignals();
		}

		// ------------------------------------------------------------------
		// RENDER
		// ------------------------------------------------------------------
		public override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			if (!IsVisible) return;
			
			// Don't draw if the user is still dragging the initial box
			if (DrawingState == DrawingState.Building && ZoneEndAnchor.IsEditing) return;
			if (Anchors.All(a => a.IsEditing)) return;

			ChartPanel chartPanel = chartControl.ChartPanels[PanelIndex];
			Point zs = ZoneStartAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point ze = ZoneEndAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point ep = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point sp = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point tp = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);

			AnchorLineStroke.RenderTarget = RenderTarget;
			EntryLineStroke.RenderTarget  = RenderTarget;
			StopLineStroke.RenderTarget   = RenderTarget;
			TargetLineStroke.RenderTarget = RenderTarget;
			OutlineStroke.RenderTarget    = RenderTarget;
			RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;

			double leftX = Math.Min(zs.X, ze.X);
			double widthX = Math.Abs(ze.X - zs.X);

			if (AreaOpacity > 0 && !IsInHitTest)
			{
				// Draw Profit Zone (Green)
				double topY = Math.Min(ep.Y, tp.Y);
				double heightY = Math.Abs(ep.Y - tp.Y);
				SharpDX.RectangleF rewardRect = new((float)leftX, (float)topY, (float)widthX, (float)heightY);
				
				Brush green = LongAreaBrush?.Clone() ?? Brushes.LimeGreen.Clone();
				green.Opacity = AreaOpacity / 100d;
				RenderTarget.FillRectangle(rewardRect, green.ToDxBrush(RenderTarget));

				// Draw Stop Zone (Red)
				topY = Math.Min(ep.Y, sp.Y);
				heightY = Math.Abs(ep.Y - sp.Y);
				SharpDX.RectangleF stopRect = new((float)leftX, (float)topY, (float)widthX, (float)heightY);
				
				Brush red = ShortAreaBrush?.Clone() ?? Brushes.Red.Clone();
				red.Opacity = AreaOpacity / 100d;
				RenderTarget.FillRectangle(stopRect, red.ToDxBrush(RenderTarget));

				// Outline the entire combined zone
				double totalTop = Math.Min(tp.Y, sp.Y);
				double totalHeight = Math.Abs(tp.Y - sp.Y);
				SharpDX.RectangleF totalRect = new((float)leftX, (float)totalTop, (float)widthX, (float)totalHeight);
				RenderTarget.DrawRectangle(totalRect, OutlineStroke.BrushDX, OutlineStroke.Width, OutlineStroke.StrokeStyle);
			}
			else
			{
				// Hit test rendering fallback
				double topY = Math.Min(sp.Y, tp.Y);
				double heightY = Math.Abs(tp.Y - sp.Y);
				RenderTarget.FillRectangle(new SharpDX.RectangleF((float)leftX, (float)topY, (float)widthX, (float)heightY), chartControl.SelectionBrush);
			}

			// DRAW LINES (Entry, Stop, Target) extending outward based on user settings
			double anchorMinX = DrawTarget ? new[] { zs.X, ep.X, sp.X, tp.X }.Min() : new[] { zs.X, ep.X, sp.X }.Min();
			double anchorMaxX = DrawTarget ? new[] { ze.X, ep.X, sp.X, tp.X }.Max() : new[] { ze.X, ep.X, sp.X }.Max();
			double lineStartX = IsExtendedLinesLeft ? chartPanel.X : anchorMinX;
			double lineEndX   = IsExtendedLinesRight ? chartPanel.X + chartPanel.W : anchorMaxX;

			// Target Line
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)tp.Y),
								  new SharpDX.Vector2((float)lineEndX,   (float)tp.Y),
								  TargetLineStroke.BrushDX, TargetLineStroke.Width, TargetLineStroke.StrokeStyle);
			
			// Stop Line
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)sp.Y),
								  new SharpDX.Vector2((float)lineEndX,   (float)sp.Y),
								  StopLineStroke.BrushDX, StopLineStroke.Width, StopLineStroke.StrokeStyle);

			// Entry Line
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)ep.Y),
								  new SharpDX.Vector2((float)lineEndX,   (float)ep.Y),
								  EntryLineStroke.BrushDX, EntryLineStroke.Width, EntryLineStroke.StrokeStyle);
		}

		// ------------------------------------------------------------------
		// LIFECYCLE
		// ------------------------------------------------------------------
		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name             = "KTX Continuation Zone Shape";
				ZoneStartAnchor  = new ChartAnchor { DisplayName = "Zone Start", IsEditing = true, DrawingTool = this };
				ZoneEndAnchor    = new ChartAnchor { DisplayName = "Zone End",   IsEditing = true, DrawingTool = this };
				EntryAnchor      = new ChartAnchor { DisplayName = "Entry",      IsEditing = false, DrawingTool = this };
				RiskAnchor       = new ChartAnchor { DisplayName = "Stop",       IsEditing = false, DrawingTool = this };
				RewardAnchor     = new ChartAnchor { DisplayName = "Target",     IsEditing = false, DrawingTool = this };
				
				DrawingState     = DrawingState.Building;
				
				LongAreaBrush    = Brushes.DarkGreen;
				ShortAreaBrush   = Brushes.DarkRed;
				AreaOpacity      = 40;
				
				OutlineStroke    = new Stroke(Brushes.White, 2f);
				AnchorLineStroke = new Stroke(Brushes.Gray, 1f);
				EntryLineStroke  = new Stroke(Brushes.DodgerBlue, 2f);
				StopLineStroke   = new Stroke(Brushes.Red, 2f);
				TargetLineStroke = new Stroke(Brushes.LimeGreen, 2f);
				
				TextAlignment    = TextLocation.ExtremeRight;
				DisplayUnit      = ValueUnit.Price;
				Ratio            = 2;
			}
			else if (State == State.Terminated)
				Dispose();
		}
	}
}