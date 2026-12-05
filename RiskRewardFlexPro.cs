// RiskRewardFlexPro.cs
// Premium edition of RiskRewardFlex that auto-submits bracket orders to NinjaTrader.
// When the "Send Order" button on the drawing is clicked, it places a market entry with
// a stop-loss at the Risk anchor price and a take-profit at the Reward anchor price,
// using the contract quantity calculated from the Risk Dollar Amount setting.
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
using NinjaTrader.Cbi;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

namespace NinjaTrader.NinjaScript.DrawingTools
{
	/// <summary>
	/// Premium Risk/Reward drawing tool that can submit a bracket order directly from the chart.
	/// Place the drawing as normal (Entry → Stop → Target), then click "Send Order" to submit
	/// a market order with attached stop-loss and take-profit at the drawn prices using the
	/// contract quantity calculated from your Risk Dollar Amount.
	/// </summary>
	public class RiskRewardFlexPro : DrawingTool
	{
		// ── layout constants ──────────────────────────────────────────────────────
		private const int	cursorSensitivity		= 15;
		private const float	stretchHandleWidth		= 16f;
		private const float	stretchHandleHeight		= 4f;
		private const float	stretchHandleOffset		= 8f;
		private const float ButtonW					= 120f;
		private const float ButtonH					= 22f;

		// ── state ─────────────────────────────────────────────────────────────────
		private ChartAnchor	editingAnchor;
		private double		entryPrice;
		private double		contractQty;
		private double		ratio				= 0;
		private double		risk;
		private double		reward;
		private double		riskDollarPerContract;
		private double		rewardDollarPerContract;
		private double		riskDollarUsed;
		private double		rewardDollarUsed;
		private float		rangePixelOffset	= 0f;
		private TimeSpan	rangeTimeOffset		= TimeSpan.Zero;
		private double		stopPrice;
		private double		targetPrice;
		private double		textleftPoint;
		private double		textRightPoint;

		// button state
		private SharpDX.RectangleF	buttonBounds;
		private bool				orderSent		= false;
		private bool				isButtonHot		= false;	// mouse hover

		// ── helpers ───────────────────────────────────────────────────────────────
		[Browsable(false)]
		private bool DrawTarget { get { return RewardAnchor != null && !RewardAnchor.IsEditing; } }

		[Browsable(false)]
		private bool DrawRisk { get { return RiskAnchor != null && !RiskAnchor.IsEditing; } }

		// ── anchors ───────────────────────────────────────────────────────────────
		[Display(Order = 1)]
		public ChartAnchor EntryAnchor	{ get; set; }
		[Display(Order = 2)]
		public ChartAnchor RiskAnchor	{ get; set; }
		[Browsable(false)]
		public ChartAnchor RewardAnchor	{ get; set; }
		[Browsable(false)]
		public ChartAnchor RangeAnchor	{ get; set; }

		public override object Icon { get { return Icons.DrawRiskReward; } }

		// ── properties ────────────────────────────────────────────────────────────
		[Browsable(false)]
		public double Ratio
		{
			get { return ratio; }
			set
			{
				if (ratio.ApproxCompare(value) == 0) return;
				ratio = value;
			}
		}

		[Range(0, double.MaxValue)]
		[NinjaScriptProperty]
		[Display(Name = "Risk Dollar Amount", GroupName = "NinjaScriptGeneral", Order = 4)]
		public double RiskDollarAmount { get; set; }

		[NinjaScriptProperty]
		[Display(Name = "Account Name", GroupName = "NinjaScriptGeneral", Order = 5,
			Description = "NinjaTrader account name to submit orders to (e.g. 'Sim101' or your live account name).")]
		public string AccountName { get; set; }

		[NinjaScriptProperty]
		[Display(Name = "Order Type", GroupName = "NinjaScriptGeneral", Order = 6,
			Description = "Market = enter immediately at market price.  Limit = enter at the drawn entry price.")]
		public OrderEntryMode EntryOrderType { get; set; }

		// ── strokes ───────────────────────────────────────────────────────────────
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolAnchor",                           GroupName = "NinjaScriptLines", Order = 3)]
		public Stroke AnchorLineStroke { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolRiskRewardLineStrokeEntry",        GroupName = "NinjaScriptLines", Order = 6)]
		public Stroke EntryLineStroke  { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolRiskRewardLineStrokeRisk",         GroupName = "NinjaScriptLines", Order = 4)]
		public Stroke StopLineStroke   { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolRiskRewardLineStrokeReward",       GroupName = "NinjaScriptLines", Order = 5)]
		public Stroke TargetLineStroke { get; set; }

		public override IEnumerable<ChartAnchor> Anchors { get { return new[] { EntryAnchor, RiskAnchor, RewardAnchor }; } }

		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolFibonacciRetracementsExtendLinesRight", GroupName = "NinjaScriptLines", Order = 2)]
		public bool IsExtendedLinesRight { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolFibonacciRetracementsExtendLinesLeft",  GroupName = "NinjaScriptLines", Order = 1)]
		public bool IsExtendedLinesLeft  { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolTextAlignment",                         GroupName = "NinjaScriptGeneral", Order = 2)]
		public TextLocation TextAlignment { get; set; }
		[Display(ResourceType = typeof(Custom.Resource), Name = "NinjaScriptDrawingToolRulerYValueDisplayUnit",                GroupName = "NinjaScriptGeneral", Order = 3)]
		public ValueUnit DisplayUnit { get; set; }

		public override bool SupportsAlerts { get { return true; } }

		// ═════════════════════════════════════════════════════════════════════════
		// STATE CHANGE
		// ═════════════════════════════════════════════════════════════════════════
		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Description			= "Premium Risk/Reward tool — draws entry/stop/target and submits bracket orders to NinjaTrader.";
				Name				= "Risk Reward Flex Pro";
				Ratio				= 2;
				RiskDollarAmount	= 100;
				AccountName			= "Sim101";
				EntryOrderType		= OrderEntryMode.Market;
				AnchorLineStroke	= new Stroke(Brushes.DarkGray,  DashStyleHelper.Solid, 1f, 50);
				EntryLineStroke		= new Stroke(Brushes.Goldenrod, DashStyleHelper.Solid, 2f);
				StopLineStroke		= new Stroke(Brushes.Crimson,   DashStyleHelper.Solid, 2f);
				TargetLineStroke	= new Stroke(Brushes.SeaGreen,  DashStyleHelper.Solid, 2f);
				EntryAnchor			= new ChartAnchor { IsEditing = true,  DrawingTool = this };
				RiskAnchor			= new ChartAnchor { IsEditing = true,  DrawingTool = this };
				RewardAnchor		= new ChartAnchor { IsEditing = true,  DrawingTool = this };
				RangeAnchor			= new ChartAnchor { IsEditing = false, DrawingTool = this };
				EntryAnchor.DisplayName  = Custom.Resource.NinjaScriptDrawingToolRiskRewardAnchorEntry;
				RiskAnchor.DisplayName   = Custom.Resource.NinjaScriptDrawingToolRiskRewardAnchorRisk;
				RewardAnchor.DisplayName = Custom.Resource.NinjaScriptDrawingToolRiskRewardAnchorReward;
				RangeAnchor.DisplayName  = "Range";
			}
			else if (State == State.Terminated)
				Dispose();
		}

		// ═════════════════════════════════════════════════════════════════════════
		// CURSOR
		// ═════════════════════════════════════════════════════════════════════════
		public override Cursor GetCursor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			switch (DrawingState)
			{
				case DrawingState.Building: return Cursors.Pen;
				case DrawingState.Moving:   return IsLocked ? Cursors.No : Cursors.SizeAll;
				case DrawingState.Editing:
					if (IsLocked) return Cursors.No;
					if (editingAnchor == RangeAnchor) return Cursors.SizeWE;
					return editingAnchor == EntryAnchor ? Cursors.SizeNESW : Cursors.SizeNWSE;
				default:
					// button hit-test — show Hand cursor when hovering the button
					if (DrawTarget && !DrawingState.Equals(DrawingState.Building) && IsInsideButton(point))
						return Cursors.Hand;

					Point entryAnchorPixelPoint = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
					ChartAnchor closest = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
					if (closest != null)
						return IsLocked ? Cursors.Arrow : closest == EntryAnchor ? Cursors.SizeNESW : Cursors.SizeNWSE;
					if (IsOverStretchHandle(chartControl, chartPanel, chartScale, point))
						return IsLocked ? Cursors.Arrow : Cursors.SizeWE;
					if (IsPointInsideDrawingBody(chartControl, chartPanel, chartScale, point))
						return IsLocked ? Cursors.Arrow : Cursors.SizeAll;

					Point  stopAnchorPixelPoint = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
					Vector anchorsVector         = stopAnchorPixelPoint - entryAnchorPixelPoint;
					if (MathHelper.IsPointAlongVector(point, entryAnchorPixelPoint, anchorsVector, cursorSensitivity))
						return IsLocked ? Cursors.Arrow : Cursors.SizeAll;

					if (!DrawTarget) return null;

					Point  targetPoint        = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
					Vector targetToEntryVector = targetPoint - entryAnchorPixelPoint;
					return MathHelper.IsPointAlongVector(point, entryAnchorPixelPoint, targetToEntryVector, cursorSensitivity)
						? IsLocked ? Cursors.Arrow : Cursors.SizeAll
						: null;
			}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// MOUSE DOWN — button click OR anchor editing
		// ═════════════════════════════════════════════════════════════════════════
		public override void OnMouseDown(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			switch (DrawingState)
			{
				case DrawingState.Building:
					if (EntryAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(EntryAnchor);
						EntryAnchor.IsEditing = false;
						RiskAnchor.IsEditing  = true;
					}
					else if (RiskAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(RiskAnchor);
						RiskAnchor.IsEditing   = false;
						RewardAnchor.IsEditing = true;
					}
					else if (RewardAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(RewardAnchor);
						RewardAnchor.IsEditing = false;
					}
					if (!EntryAnchor.IsEditing && !RiskAnchor.IsEditing && !RewardAnchor.IsEditing)
					{
						SyncRangeAnchorToRightEdge();
						DrawingState = DrawingState.Normal;
						IsSelected   = true;
					}
					break;

				case DrawingState.Normal:
					Point point = dataPoint.GetPoint(chartControl, chartPanel, chartScale);

					// ── "Send Order" button click ──────────────────────────────
					if (DrawTarget && IsInsideButton(point))
					{
						SubmitBracketOrder(chartControl);
						return;
					}

					if (IsOverStretchHandle(chartControl, chartPanel, chartScale, point))
					{
						editingAnchor         = RangeAnchor;
						RangeAnchor.IsEditing = true;
						DrawingState          = DrawingState.Editing;
						break;
					}
					editingAnchor = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
					if (editingAnchor != null)
					{
						editingAnchor.IsEditing = true;
						DrawingState            = DrawingState.Editing;
					}
					else if (GetCursor(chartControl, chartPanel, chartScale, point) == null)
						IsSelected = false;
					else
					{
						CaptureRangeOffset();
						DrawingState = DrawingState.Moving;
					}
					break;
			}
		}

		public override void OnMouseMove(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (IsLocked && DrawingState != DrawingState.Building || !IsVisible)
				return;

			// track hover state for button redraw
			if (DrawTarget && DrawingState == DrawingState.Normal)
			{
				Point mp = dataPoint.GetPoint(chartControl, chartPanel, chartScale);
				bool hot = IsInsideButton(mp);
				if (hot != isButtonHot)
				{
					isButtonHot = hot;
					// force redraw so button colour updates
					chartControl.InvalidateVisual();
				}
			}

			if (DrawingState == DrawingState.Building)
			{
				if (EntryAnchor.IsEditing)       dataPoint.CopyDataValues(EntryAnchor);
				else if (RiskAnchor.IsEditing)   dataPoint.CopyDataValues(RiskAnchor);
				else if (RewardAnchor.IsEditing) dataPoint.CopyDataValues(RewardAnchor);
			}
			else if (DrawingState == DrawingState.Editing && editingAnchor != null)
			{
				if (editingAnchor == RangeAnchor)
					UpdateRangeAnchor(chartControl, chartPanel, chartScale, dataPoint);
				else
					dataPoint.CopyDataValues(editingAnchor);
			}
			else if (DrawingState == DrawingState.Moving)
			{
				foreach (ChartAnchor anchor in Anchors)
					anchor.MoveAnchor(InitialMouseDownAnchor, dataPoint, chartControl, chartPanel, chartScale, this);
				UpdateRangeAnchorForMove();
			}
		}

		public override void OnMouseUp(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (DrawingState == DrawingState.Building) return;
			if (DrawingState == DrawingState.Editing || DrawingState == DrawingState.Moving)
				DrawingState = DrawingState.Normal;
			if (editingAnchor != null)
				editingAnchor.IsEditing = false;
			editingAnchor = null;
		}

		// ═════════════════════════════════════════════════════════════════════════
		// ORDER SUBMISSION
		// ═════════════════════════════════════════════════════════════════════════
		private void SubmitBracketOrder(ChartControl chartControl)
		{
			if (contractQty < 1)
			{
				System.Windows.MessageBox.Show(
					"Contract quantity is 0. Check your Risk Dollar Amount and Stop distance.",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
				return;
			}

			if (orderSent)
			{
				var result = System.Windows.MessageBox.Show(
					"An order has already been sent for this drawing. Send again?",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
				if (result != System.Windows.MessageBoxResult.Yes)
					return;
			}

			// resolve account
			Account account = Account.All.FirstOrDefault(a => a.Name.Equals(AccountName, StringComparison.OrdinalIgnoreCase));
			if (account == null)
			{
				System.Windows.MessageBox.Show(
					$"Account '{AccountName}' not found. Check the Account Name property.",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
				return;
			}

			Instrument instrument = AttachedTo != null ? AttachedTo.Instrument : null;
			if (instrument == null)
			{
				System.Windows.MessageBox.Show(
					"Could not determine instrument from chart.",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
				return;
			}

			// direction: entry above stop → long; entry below stop → short
			bool isLong        = entryPrice > stopPrice;
			OrderAction action = isLong ? OrderAction.Buy : OrderAction.SellShort;
			int qty            = (int)contractQty;

			try
			{
				string oco = Guid.NewGuid().ToString("N");
				Order entryOrder;

				if (EntryOrderType == OrderEntryMode.Market)
				{
					// Market entry
					entryOrder = account.CreateOrder(instrument, action, OrderType.Market,
						OrderEntry.Manual, TimeInForce.Day, qty, 0, 0, "", "Entry", DateTime.MaxValue, null);
				}
				else
				{
					// Limit entry at the drawn entry price
					entryOrder = account.CreateOrder(instrument, action, OrderType.Limit,
						OrderEntry.Manual, TimeInForce.Day, qty, entryPrice, 0, "", "Entry", DateTime.MaxValue, null);
				}

				// Stop-loss
				OrderAction slAction = isLong ? OrderAction.Sell : OrderAction.BuyToCover;
				Order stopOrder = account.CreateOrder(instrument, slAction, OrderType.StopMarket,
					OrderEntry.Manual, TimeInForce.Day, qty, 0, stopPrice, oco, "StopLoss", DateTime.MaxValue, null);

				// Take-profit
				OrderAction tpAction = isLong ? OrderAction.Sell : OrderAction.BuyToCover;
				Order targetOrder = account.CreateOrder(instrument, tpAction, OrderType.Limit,
					OrderEntry.Manual, TimeInForce.Day, qty, targetPrice, 0, oco, "TakeProfit", DateTime.MaxValue, null);

				account.Submit(new[] { entryOrder, stopOrder, targetOrder });

				orderSent = true;
				// force button colour update
				chartControl.InvalidateVisual();

				System.Windows.MessageBox.Show(
					$"Orders submitted!\n\nDirection : {(isLong ? "LONG" : "SHORT")}\nContracts : {qty}\nEntry     : {entryPrice}\nStop      : {stopPrice}\nTarget    : {targetPrice}\nRisk $    : {Core.Globals.FormatCurrency(riskDollarUsed)}\nReward $  : {Core.Globals.FormatCurrency(rewardDollarUsed)}",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
			}
			catch (Exception ex)
			{
				System.Windows.MessageBox.Show(
					$"Order submission failed:\n{ex.Message}",
					"Risk Reward Flex Pro", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
			}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// RENDER
		// ═════════════════════════════════════════════════════════════════════════
		public override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			if (!IsVisible) return;
			if (Anchors.All(a => a.IsEditing)) return;

			ChartPanel chartPanel = chartControl.ChartPanels[PanelIndex];
			Point entryPoint  = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point stopPoint   = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point targetPoint = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);

			AnchorLineStroke.RenderTarget = RenderTarget;
			EntryLineStroke.RenderTarget  = RenderTarget;
			StopLineStroke.RenderTarget   = RenderTarget;

			RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;
			RenderTarget.DrawLine(entryPoint.ToVector2(), stopPoint.ToVector2(),
				AnchorLineStroke.BrushDX, AnchorLineStroke.Width, AnchorLineStroke.StrokeStyle);

			double anchorMinX = DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Min() : new[] { entryPoint.X, stopPoint.X }.Min();
			double anchorMaxX = DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Max() : new[] { entryPoint.X, stopPoint.X }.Max();
			float  rightEdgeX = GetRightEdgeX(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint);
			double lineStartX = IsExtendedLinesLeft  ? chartPanel.X : anchorMinX;
			double lineEndX   = IsExtendedLinesRight ? chartPanel.X + chartPanel.W : Math.Max(anchorMaxX, rightEdgeX);

			SharpDX.Vector2 entryStartVector = new SharpDX.Vector2((float)lineStartX, (float)entryPoint.Y);
			SharpDX.Vector2 entryEndVector   = new SharpDX.Vector2((float)lineEndX,   (float)entryPoint.Y);
			SharpDX.Vector2 stopStartVector  = new SharpDX.Vector2((float)lineStartX, (float)stopPoint.Y);
			SharpDX.Vector2 stopEndVector    = new SharpDX.Vector2((float)lineEndX,   (float)stopPoint.Y);

			using (var riskFillBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(220, 64,  64,  90)))
			using (var rewardFillBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(27,  156, 133, 90)))
			using (var durationBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(210, 210, 210, 220)))
			{
				SharpDX.Direct2D1.Brush tmpBrush = IsInHitTest ? chartControl.SelectionBrush : AnchorLineStroke.BrushDX;

				if (DrawRisk)
				{
					SharpDX.RectangleF riskRect = BuildZoneRectangle((float)lineStartX, (float)lineEndX, (float)entryPoint.Y, (float)stopPoint.Y);
					RenderTarget.FillRectangle(riskRect, riskFillBrush);
				}

				if (DrawTarget)
				{
					SharpDX.RectangleF rewardRect = BuildZoneRectangle((float)lineStartX, (float)lineEndX, (float)entryPoint.Y, (float)targetPoint.Y);
					RenderTarget.FillRectangle(rewardRect, rewardFillBrush);

					AnchorLineStroke.RenderTarget = RenderTarget;
					RenderTarget.DrawLine(entryPoint.ToVector2(), targetPoint.ToVector2(),
						tmpBrush, AnchorLineStroke.Width, AnchorLineStroke.StrokeStyle);

					TargetLineStroke.RenderTarget = RenderTarget;
					SharpDX.Vector2 targetStartVector = new SharpDX.Vector2((float)lineStartX, (float)targetPoint.Y);
					SharpDX.Vector2 targetEndVector   = new SharpDX.Vector2((float)lineEndX,   (float)targetPoint.Y);
					tmpBrush = IsInHitTest ? chartControl.SelectionBrush : TargetLineStroke.BrushDX;
					RenderTarget.DrawLine(targetStartVector, targetEndVector,
						tmpBrush, TargetLineStroke.Width, TargetLineStroke.StrokeStyle);

					DrawPriceText(RewardAnchor, targetPoint, targetPrice, chartControl, chartPanel, chartScale);
				}

				tmpBrush = IsInHitTest ? chartControl.SelectionBrush : EntryLineStroke.BrushDX;
				RenderTarget.DrawLine(entryStartVector, entryEndVector,
					tmpBrush, EntryLineStroke.Width, EntryLineStroke.StrokeStyle);
				DrawPriceText(EntryAnchor, entryPoint, entryPrice, chartControl, chartPanel, chartScale);

				if (DrawRisk)
				{
					tmpBrush = IsInHitTest ? chartControl.SelectionBrush : StopLineStroke.BrushDX;
					RenderTarget.DrawLine(stopStartVector, stopEndVector,
						tmpBrush, StopLineStroke.Width, StopLineStroke.StrokeStyle);
					DrawPriceText(RiskAnchor, stopPoint, stopPrice, chartControl, chartPanel, chartScale);
				}

				if (DrawTarget)
				{
					CalculateMeasurement();
					DrawDurationBar(chartControl, chartPanel, entryPoint, stopPoint, targetPoint, durationBrush, (float)lineStartX, (float)lineEndX);
					DrawMeasurementText(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint);
					DrawStretchHandle(entryPoint, stopPoint, targetPoint, rightEdgeX, durationBrush);

					// ── "Send Order" button ─────────────────────────────────────────
					if (DrawingState != DrawingState.Building)
						DrawOrderButton(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint, rightEdgeX);
				}
			}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// BUTTON RENDERING
		// ═════════════════════════════════════════════════════════════════════════
		private void DrawOrderButton(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale,
			Point entryPoint, Point stopPoint, Point targetPoint, float rightEdgeX)
		{
			// Position button at the right edge, vertically centred between entry and target
			float midY    = (float)((entryPoint.Y + targetPoint.Y) / 2.0);
			float btnLeft = rightEdgeX + 8f;
			float btnTop  = midY - ButtonH / 2f;

			buttonBounds = new SharpDX.RectangleF(btnLeft, btnTop, ButtonW, ButtonH);

			// Colours: green when not sent / grey when already sent / brighter on hover
			SharpDX.Color bgColor = orderSent
				? new SharpDX.Color(100, 100, 100, 220)
				: (isButtonHot ? new SharpDX.Color(0, 200, 80, 240) : new SharpDX.Color(0, 160, 60, 220));
			SharpDX.Color borderColor = orderSent
				? new SharpDX.Color(140, 140, 140, 255)
				: new SharpDX.Color(0, 220, 100, 255);

			using (var bgBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, bgColor))
			using (var borderBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, borderColor))
			using (var textBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(255, 255, 255, 255)))
			{
				RenderTarget.FillRoundedRectangle(new SharpDX.Direct2D1.RoundedRectangle
					{ Rect = buttonBounds, RadiusX = 4f, RadiusY = 4f }, bgBrush);
				RenderTarget.DrawRoundedRectangle(new SharpDX.Direct2D1.RoundedRectangle
					{ Rect = buttonBounds, RadiusX = 4f, RadiusY = 4f }, borderBrush, 1.5f);

				SimpleFont wpfFont = chartControl.Properties.LabelFont ?? new SimpleFont();
				using (SharpDX.DirectWrite.TextFormat tf = wpfFont.ToDirectWriteTextFormat())
				{
					tf.TextAlignment = SharpDX.DirectWrite.TextAlignment.Center;
					tf.WordWrapping  = SharpDX.DirectWrite.WordWrapping.NoWrap;

					string label = orderSent ? "✓ Sent" : "▶ Send Order";
					using (SharpDX.DirectWrite.TextLayout tl = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, label, tf, ButtonW, ButtonH))
					{
						float tx = btnLeft + (ButtonW - tl.Metrics.Width) / 2f;
						float ty = btnTop  + (ButtonH - tl.Metrics.Height) / 2f;
						RenderTarget.DrawTextLayout(new SharpDX.Vector2(tx, ty), tl, textBrush,
							SharpDX.Direct2D1.DrawTextOptions.NoSnap);
					}
				}
			}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// MEASUREMENT & TEXT HELPERS (mirrored from RiskRewardFlex)
		// ═════════════════════════════════════════════════════════════════════════
		private double CalculateMeasurement()
		{
			entryPrice  = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(EntryAnchor.Price);
			stopPrice   = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(RiskAnchor.Price);
			targetPrice = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(RewardAnchor.Price);
			risk        = Math.Abs(entryPrice - stopPrice);
			reward      = Math.Abs(targetPrice - entryPrice);
			riskDollarPerContract   = risk   * AttachedTo.Instrument.MasterInstrument.PointValue;
			rewardDollarPerContract = reward * AttachedTo.Instrument.MasterInstrument.PointValue;
			contractQty    = RiskDollarAmount > 0 && riskDollarPerContract > 0
				? Math.Floor(RiskDollarAmount / riskDollarPerContract) : 0;
			riskDollarUsed   = contractQty * riskDollarPerContract;
			rewardDollarUsed = contractQty * rewardDollarPerContract;
			ratio = risk.ApproxCompare(0) == 0 ? 0 : reward / risk;
			return ratio;
		}

		private void DrawMeasurementText(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale,
			Point entryPoint, Point stopPoint, Point targetPoint)
		{
			SimpleFont wpfFont = chartControl.Properties.LabelFont ?? new SimpleFont();
			using (SharpDX.DirectWrite.TextFormat tf = wpfFont.ToDirectWriteTextFormat())
			{
				tf.TextAlignment = SharpDX.DirectWrite.TextAlignment.Leading;
				tf.WordWrapping  = SharpDX.DirectWrite.WordWrapping.NoWrap;

				string text = $"R:R {ratio:0.##} | Qty {contractQty:0} | Risk {Core.Globals.FormatCurrency(riskDollarUsed)} | Reward {Core.Globals.FormatCurrency(rewardDollarUsed)}";
				using (SharpDX.DirectWrite.TextLayout tl = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, tf, chartPanel.W, tf.FontSize))
				{
					float left  = (float)Math.Min(entryPoint.X, Math.Min(stopPoint.X, targetPoint.X));
					float right = GetRightEdgeX(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint);
					float top   = (float)Math.Min(Math.Min(entryPoint.Y, stopPoint.Y), targetPoint.Y);
					float x     = left + ((right - left) / 2f) - (tl.Metrics.Width / 2f);
					float y     = top + 8f;
					x = Math.Max(left + 4f, Math.Min(x, right - tl.Metrics.Width - 4f));

					using (var white = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(255, 255, 255, 255)))
					using (var bg    = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color(20, 20, 20, 180)))
					{
						RenderTarget.FillRectangle(new SharpDX.RectangleF(x - 4f, y - 2f, tl.Metrics.Width + 8f, tl.Metrics.Height + 4f), bg);
						RenderTarget.DrawTextLayout(new SharpDX.Vector2(x, y), tl, white, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
					}
				}
			}
		}

		private void DrawPriceText(ChartAnchor anchor, Point point, double price,
			ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale)
		{
			if (TextAlignment == TextLocation.Off) return;

			ChartBars chartBars = GetAttachedToChartBars();
			if (chartBars == null) return;

			if (!IsUserDrawn)
				price = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(anchor.Price);

			string priceString = GetPriceString(price, chartBars);
			Stroke color;
			textleftPoint  = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale).X;
			textRightPoint = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale).X;

			if      (anchor == RewardAnchor) color = TargetLineStroke;
			else if (anchor == RiskAnchor)   color = StopLineStroke;
			else if (anchor == EntryAnchor)  color = EntryLineStroke;
			else                             color = AnchorLineStroke;

			SimpleFont wpfFont = chartControl.Properties.LabelFont ?? new SimpleFont();
			using (SharpDX.DirectWrite.TextFormat tf = wpfFont.ToDirectWriteTextFormat())
			{
				tf.TextAlignment = SharpDX.DirectWrite.TextAlignment.Leading;
				tf.WordWrapping  = SharpDX.DirectWrite.WordWrapping.NoWrap;
				using (SharpDX.DirectWrite.TextLayout tl = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, priceString, tf, chartPanel.H, tf.FontSize))
				{
					if (RiskAnchor.Time <= EntryAnchor.Time)
					{
						if (!IsExtendedLinesLeft && !IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textRightPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = textRightPoint - tl.Metrics.Width;
						}
						else if (IsExtendedLinesLeft && !IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textRightPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = chartPanel.X;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = textRightPoint - tl.Metrics.Width;
						}
						else if (!IsExtendedLinesLeft && IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textRightPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = chartPanel.W - tl.Metrics.Width;
						}
						else if (IsExtendedLinesLeft && IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textleftPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textRightPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = chartPanel.W - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = chartPanel.X;
						}
					}
					else
					{
						if (!IsExtendedLinesLeft && !IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textleftPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = textleftPoint - tl.Metrics.Width;
						}
						else if (IsExtendedLinesLeft && !IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textleftPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = chartPanel.X;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = textleftPoint - tl.Metrics.Width;
						}
						else if (!IsExtendedLinesLeft && IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textleftPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = chartPanel.W - tl.Metrics.Width;
						}
						else if (IsExtendedLinesLeft && IsExtendedLinesRight)
						{
							if (TextAlignment == TextLocation.InsideLeft) point.X = textRightPoint;
							else if (TextAlignment == TextLocation.InsideRight) point.X = textleftPoint - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeRight) point.X = chartPanel.W - tl.Metrics.Width;
							else if (TextAlignment == TextLocation.ExtremeLeft) point.X = chartPanel.X;
						}
					}
					RenderTarget.DrawTextLayout(new SharpDX.Vector2((float)point.X, (float)point.Y), tl, color.BrushDX, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				}
			}
		}

		private string GetPriceString(double price, ChartBars chartBars)
		{
			double yValueEntry = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(EntryAnchor.Price);
			double tickSize    = AttachedTo.Instrument.MasterInstrument.TickSize;
			double pointValue  = AttachedTo.Instrument.MasterInstrument.PointValue;

			switch (DisplayUnit)
			{
				case ValueUnit.Currency:
					if (AttachedTo.Instrument.MasterInstrument.InstrumentType == InstrumentType.Forex)
						return price > yValueEntry
							? Core.Globals.FormatCurrency((price - yValueEntry) / tickSize * (tickSize * pointValue * Account.All[0].ForexLotSize))
							: Core.Globals.FormatCurrency((yValueEntry - price) / tickSize * (tickSize * pointValue * Account.All[0].ForexLotSize));
					else
						return price > yValueEntry
							? Core.Globals.FormatCurrency((price - yValueEntry) / tickSize * (tickSize * pointValue))
							: Core.Globals.FormatCurrency((yValueEntry - price) / tickSize * (tickSize * pointValue));
				case ValueUnit.Percent:
					return price > yValueEntry
						? ((price - yValueEntry) / yValueEntry).ToString("P", Core.Globals.GeneralOptions.CurrentCulture)
						: ((yValueEntry - price) / yValueEntry).ToString("P", Core.Globals.GeneralOptions.CurrentCulture);
				case ValueUnit.Ticks:
					return price > yValueEntry
						? ((price - yValueEntry) / tickSize).ToString("F0")
						: ((yValueEntry - price) / tickSize).ToString("F0");
				case ValueUnit.Pips:
					return price > yValueEntry
						? ((price - yValueEntry) / tickSize / 10).ToString("F0")
						: ((yValueEntry - price) / tickSize / 10).ToString("F0");
				default:
					return chartBars.Bars.Instrument.MasterInstrument.FormatPrice(price);
			}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// ALERT SUPPORT
		// ═════════════════════════════════════════════════════════════════════════
		public override IEnumerable<AlertConditionItem> GetAlertConditionItems()
		{
			return Anchors.Select(anchor => new AlertConditionItem { Name = anchor.DisplayName, ShouldOnlyDisplayName = true, Tag = anchor });
		}

		public override bool IsAlertConditionTrue(AlertConditionItem conditionItem, Condition condition,
			ChartAlertValue[] values, ChartControl chartControl, ChartScale chartScale)
		{
			ChartAnchor chartAnchor = conditionItem.Tag as ChartAnchor;
			if (chartAnchor == null) return false;

			ChartPanel chartPanel = chartControl.ChartPanels[PanelIndex];
			double alertY         = chartScale.GetYByValue(chartAnchor.Price);
			Point  entryPoint     = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point  stopPoint      = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point  targetPoint    = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
			double anchorMinX     = DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Min() : new[] { entryPoint.X, stopPoint.X }.Min();
			double anchorMaxX     = DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Max() : new[] { entryPoint.X, stopPoint.X }.Max();
			double lineStartX     = IsExtendedLinesLeft  ? chartPanel.X : anchorMinX;
			double lineEndX       = IsExtendedLinesRight ? chartPanel.X + chartPanel.W : GetRightEdgeX(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint);

			double firstBarX = chartControl.GetXByTime(values[0].Time);
			double firstBarY = chartScale.GetYByValue(values[0].Value);
			if (lineEndX < firstBarX) return false;

			Point lineStartPoint = new Point(lineStartX, alertY);
			Point lineEndPoint   = new Point(lineEndX,   alertY);
			Point barPoint       = new Point(firstBarX, firstBarY);
			MathHelper.PointLineLocation pointLocation = MathHelper.GetPointLineLocation(lineStartPoint, lineEndPoint, barPoint);

			switch (condition)
			{
				case Condition.Greater:      return pointLocation == MathHelper.PointLineLocation.LeftOrAbove;
				case Condition.GreaterEqual: return pointLocation == MathHelper.PointLineLocation.LeftOrAbove || pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.Less:         return pointLocation == MathHelper.PointLineLocation.RightOrBelow;
				case Condition.LessEqual:    return pointLocation == MathHelper.PointLineLocation.RightOrBelow || pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.Equals:       return pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.NotEqual:     return pointLocation != MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.CrossAbove:
				case Condition.CrossBelow:
					bool Predicate(ChartAlertValue v)
					{
						double bx = chartControl.GetXByTime(v.Time);
						double by = chartScale.GetYByValue(v.Value);
						var pl = MathHelper.GetPointLineLocation(lineStartPoint, lineEndPoint, new Point(bx, by));
						return condition == Condition.CrossAbove
							? pl == MathHelper.PointLineLocation.LeftOrAbove
							: pl == MathHelper.PointLineLocation.RightOrBelow;
					}
					return MathHelper.DidPredicateCross(values, Predicate);
			}
			return false;
		}

		// ═════════════════════════════════════════════════════════════════════════
		// SELECTION / VISIBILITY
		// ═════════════════════════════════════════════════════════════════════════
		public override Point[] GetSelectionPoints(ChartControl chartControl, ChartScale chartScale)
		{
			ChartPanel chartPanel = chartControl.ChartPanels[chartScale.PanelIndex];
			Point entryPoint = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point stopPoint  = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			if (!DrawTarget) return new[] { entryPoint, stopPoint };
			Point targetPoint = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
			return new[] { entryPoint, stopPoint, targetPoint };
		}

		public override bool IsVisibleOnChart(ChartControl chartControl, ChartScale chartScale,
			DateTime firstTimeOnChart, DateTime lastTimeOnChart)
		{
			return DrawingState == DrawingState.Building || Anchors.Any(a => a.Time >= firstTimeOnChart && a.Time <= lastTimeOnChart);
		}

		public override void OnCalculateMinMax()
		{
			MinValue = double.MaxValue;
			MaxValue = double.MinValue;
			if (!IsVisible) return;
			if (Anchors.Any(a => !a.IsEditing))
				foreach (ChartAnchor anchor in Anchors)
				{
					if (anchor.DisplayName == RewardAnchor.DisplayName && !DrawTarget) continue;
					MinValue = Math.Min(anchor.Price, MinValue);
					MaxValue = Math.Max(anchor.Price, MaxValue);
				}
		}

		// ═════════════════════════════════════════════════════════════════════════
		// GEOMETRY HELPERS (identical logic to RiskRewardFlex)
		// ═════════════════════════════════════════════════════════════════════════
		private SharpDX.RectangleF BuildZoneRectangle(float left, float right, float firstY, float secondY)
		{
			float top    = Math.Min(firstY, secondY);
			float bottom = Math.Max(firstY, secondY);
			return new SharpDX.RectangleF(left, top, Math.Max(1f, right - left), Math.Max(1f, bottom - top));
		}

		private void DrawDurationBar(ChartControl chartControl, ChartPanel chartPanel,
			Point entryPoint, Point stopPoint, Point targetPoint,
			SharpDX.Direct2D1.SolidColorBrush brush, float left, float right)
		{
			float top  = (float)Math.Min(entryPoint.Y, Math.Min(stopPoint.Y, targetPoint.Y));
			float barY = Math.Max((float)chartPanel.Y + 24f, top - 24f);
			RenderTarget.DrawLine(new SharpDX.Vector2(left, barY), new SharpDX.Vector2(right, barY), brush, 2f);
			RenderTarget.DrawLine(new SharpDX.Vector2(left, barY - 5f), new SharpDX.Vector2(left, barY + 5f), brush, 2f);
			RenderTarget.DrawLine(new SharpDX.Vector2(right, barY - 5f), new SharpDX.Vector2(right, barY + 5f), brush, 2f);

			SimpleFont wpfFont = chartControl.Properties.LabelFont ?? new SimpleFont();
			using (SharpDX.DirectWrite.TextFormat tf = wpfFont.ToDirectWriteTextFormat())
			{
				tf.TextAlignment = SharpDX.DirectWrite.TextAlignment.Leading;
				tf.WordWrapping  = SharpDX.DirectWrite.WordWrapping.NoWrap;
				string text = GetDurationText();
				using (SharpDX.DirectWrite.TextLayout tl = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, tf, 220, tf.FontSize))
				{
					float textX = left + ((right - left) / 2f) - (tl.Metrics.Width / 2f);
					float textY = barY - tl.Metrics.Height - 6f;
					RenderTarget.DrawTextLayout(new SharpDX.Vector2(textX, textY), tl, brush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				}
			}
		}

		private void DrawStretchHandle(Point entryPoint, Point stopPoint, Point targetPoint,
			float rightEdgeX, SharpDX.Direct2D1.SolidColorBrush brush)
		{
			RenderTarget.FillRectangle(GetStretchHandleBounds(entryPoint, stopPoint, targetPoint, rightEdgeX), brush);
		}

		private string GetDurationText()
		{
			int startSlot = (int)Math.Min(EntryAnchor.SlotIndex, Math.Min(RiskAnchor.SlotIndex, RewardAnchor.SlotIndex));
			int endSlot   = (int)Math.Max(EntryAnchor.SlotIndex, Math.Max(RiskAnchor.SlotIndex, RewardAnchor.SlotIndex));
			if (RangeAnchor != null) endSlot = Math.Max(endSlot, (int)RangeAnchor.SlotIndex);
			int bars = Math.Abs(endSlot - startSlot);

			DateTime startTime = EntryAnchor.Time, endTime = EntryAnchor.Time;
			if (RiskAnchor.Time   < startTime) startTime = RiskAnchor.Time;
			if (RewardAnchor.Time < startTime) startTime = RewardAnchor.Time;
			if (RiskAnchor.Time   > endTime)   endTime   = RiskAnchor.Time;
			if (RewardAnchor.Time > endTime)   endTime   = RewardAnchor.Time;
			if (RangeAnchor != null && RangeAnchor.Time > endTime) endTime = RangeAnchor.Time;

			TimeSpan span = endTime - startTime;
			if (span.TotalHours >= 1)   return $"{bars} bars | {span.TotalHours:0.#}h";
			if (span.TotalMinutes >= 1) return $"{bars} bars | {span.TotalMinutes:0}m";
			return $"{bars} bars | {Math.Max(0, span.TotalSeconds):0}s";
		}

		[EditorBrowsable(EditorBrowsableState.Never)]
		public void SetReward()
		{
			if (Anchors == null || AttachedTo == null) return;
			entryPrice          = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(EntryAnchor.Price);
			stopPrice           = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(RiskAnchor.Price);
			double r            = entryPrice - stopPrice;
			targetPrice         = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(entryPrice + r * Ratio);
			RewardAnchor.Price  = targetPrice;
			RewardAnchor.IsEditing = false;
			SyncRangeAnchorToRightEdge();
		}

		[EditorBrowsable(EditorBrowsableState.Never)]
		public void SetRisk()
		{
			if (Anchors == null || AttachedTo == null) return;
			entryPrice       = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(EntryAnchor.Price);
			targetPrice      = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(RewardAnchor.Price);
			double rw        = targetPrice - entryPrice;
			stopPrice        = AttachedTo.Instrument.MasterInstrument.RoundToTickSize(entryPrice - rw / Ratio);
			RiskAnchor.Price = stopPrice;
			RiskAnchor.IsEditing = false;
			SyncRangeAnchorToRightEdge();
		}

		private SharpDX.RectangleF GetStretchHandleBounds(Point entryPoint, Point stopPoint, Point targetPoint, float rightEdgeX)
		{
			float top     = (float)Math.Min(entryPoint.Y, Math.Min(stopPoint.Y, targetPoint.Y));
			float bottom  = (float)Math.Max(entryPoint.Y, Math.Max(stopPoint.Y, targetPoint.Y));
			float centerY = top + ((bottom - top) / 2f);
			return new SharpDX.RectangleF(rightEdgeX - (stretchHandleWidth / 2f), centerY - (stretchHandleHeight / 2f), stretchHandleWidth, stretchHandleHeight);
		}

		private void CaptureRangeOffset()
		{
			if (RangeAnchor == null) return;
			ChartAnchor right = GetRightMostCoreAnchor();
			rangeTimeOffset = RangeAnchor.Time - right.Time;
		}

		private bool IsPointInsideDrawingBody(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			if (!DrawRisk || !DrawTarget) return false;
			Point entryPoint  = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point stopPoint   = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point targetPoint = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
			float left   = (float)Math.Min(entryPoint.X, Math.Min(stopPoint.X, targetPoint.X));
			float right  = GetRightEdgeX(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint);
			float top    = (float)Math.Min(entryPoint.Y, Math.Min(stopPoint.Y, targetPoint.Y));
			float bottom = (float)Math.Max(entryPoint.Y, Math.Max(stopPoint.Y, targetPoint.Y));
			return point.X >= left && point.X <= right && point.Y >= top && point.Y <= bottom;
		}

		private bool IsInsideButton(Point point)
		{
			if (buttonBounds.Width == 0) return false;
			return point.X >= buttonBounds.Left && point.X <= buttonBounds.Right
				&& point.Y >= buttonBounds.Top  && point.Y <= buttonBounds.Bottom;
		}

		private float GetRightEdgeX(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale,
			Point entryPoint, Point stopPoint, Point targetPoint)
		{
			float coreRight = (float)Math.Max(entryPoint.X, Math.Max(stopPoint.X, targetPoint.X));
			return Math.Max(coreRight, coreRight + rangePixelOffset);
		}

		private bool IsOverStretchHandle(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			if (!DrawTarget || RangeAnchor == null) return false;
			Point entryPoint  = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point stopPoint   = RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point targetPoint = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
			SharpDX.RectangleF hb = GetStretchHandleBounds(entryPoint, stopPoint, targetPoint,
				GetRightEdgeX(chartControl, chartPanel, chartScale, entryPoint, stopPoint, targetPoint));
			return point.X >= hb.Left - stretchHandleOffset && point.X <= hb.Left + hb.Width  + stretchHandleOffset
				&& point.Y >= hb.Top  - stretchHandleOffset && point.Y <= hb.Top  + hb.Height + stretchHandleOffset;
		}

		private void UpdateRangeAnchor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (RangeAnchor == null) return;
			ChartAnchor rightmost = GetRightMostCoreAnchor();
			Point minPoint  = rightmost.GetPoint(chartControl, chartPanel, chartScale);
			Point curPoint  = dataPoint.GetPoint(chartControl, chartPanel, chartScale);
			if (curPoint.X <= minPoint.X) { rightmost.CopyDataValues(RangeAnchor); rangePixelOffset = 0f; }
			else { dataPoint.CopyDataValues(RangeAnchor); rangePixelOffset = (float)(curPoint.X - minPoint.X); }
			RangeAnchor.Price   = EntryAnchor.Price;
			rangeTimeOffset     = RangeAnchor.Time - rightmost.Time;
		}

		private void SyncRangeAnchorToRightEdge()
		{
			if (RangeAnchor == null) return;
			GetRightMostCoreAnchor().CopyDataValues(RangeAnchor);
			RangeAnchor.Price     = EntryAnchor.Price;
			RangeAnchor.IsEditing = false;
			rangePixelOffset      = 0f;
			rangeTimeOffset       = TimeSpan.Zero;
		}

		private ChartAnchor GetRightMostCoreAnchor()
		{
			ChartAnchor r = EntryAnchor;
			if (RiskAnchor.SlotIndex   > r.SlotIndex) r = RiskAnchor;
			if (RewardAnchor.SlotIndex > r.SlotIndex) r = RewardAnchor;
			return r;
		}

		private void UpdateRangeAnchorForMove()
		{
			if (RangeAnchor == null) return;
			ChartAnchor rightmost = GetRightMostCoreAnchor();
			rightmost.CopyDataValues(RangeAnchor);
			RangeAnchor.Time  = rightmost.Time + rangeTimeOffset;
			RangeAnchor.Price = EntryAnchor.Price;
		}
	}

	/// <summary>Controls whether the entry order is placed at market or as a limit at the drawn entry price.</summary>
	public enum OrderEntryMode
	{
		[Display(Name = "Market")]
		Market,
		[Display(Name = "Limit (at entry price)")]
		Limit
	}
}