using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Sharp.EL9300 {
	public partial class EquationEditor : UserControl {

		#region Types

		private struct TextBounds {
			public int Index;
			public RectangleF Bounds;
			public TextBounds(int index, RectangleF bounds) {
				Index = index;
				Bounds = bounds;
			}
		}

		#endregion

		#region Validation

		static bool Validate(byte[] value, out string message) {
			message = default;
			if (value.Length < 1) {
				message = "Equation is empty.";
			} else if (value[value.Length - 1] != 0xFF) {
				message = "Equation does not end in 0xFF terminator.";
			} else {
				for (int i = 1; i < value.Length - 2; ++i) {
					if (value[i] == 0x3D && IsOperatorTokenCannotFollowSubexpression(value[i + 1])) {
						var subexpressionStart = FindSubexpressionStart(value, i);
						if (subexpressionStart < 1 || value[subexpressionStart - 1] != 0xA3) {
							message = "Equation contains a power attached directly to a subexpression.";
							break;
						}
					}
				}

			}
			return string.IsNullOrEmpty(message);
		}

		#endregion

		#region Properties

		public event EventHandler EquationChanged;

		protected virtual void OnEquationChanged(EventArgs e) {
			EquationChanged?.Invoke(this, e);
		}

		private byte[] equation = new byte[] { 0xFF };
		[Browsable(false), EditorBrowsable(EditorBrowsableState.Never)]
		public byte[] Equation {
			get {
				var value = new byte[equation.Length];
				Array.Copy(equation, value, equation.Length);
				return value;
			}
			set {
				if (!Validate(value, out string message)) {
					throw new ArgumentException(message);
				}
				equation = new byte[value.Length];
				Array.Copy(value, equation, value.Length);
				selectionStart = -1;
				SelectionStart = 0;
				OnEquationChanged(new EventArgs());
			}
		}

		public event EventHandler SelectionChanged;

		protected virtual void OnSelectionChanged(EventArgs e) {
			SelectionChanged?.Invoke(this, e);
		}

		private int selectionStart = 0;
		[DefaultValue(0)]
		[Browsable(false), EditorBrowsable(EditorBrowsableState.Never)]
		public int SelectionStart {
			get => selectionStart;
			set {
				if (value < 0 || value > Equation.Length) {
					throw new InvalidOperationException();
				}
				if (selectionStart != value) {
					selectionStart = value;
					OnSelectionChanged(new EventArgs());
					scrollToCaretPending = true;
					Invalidate();
				} else {
					ScrollToCaret();
				}
			}
		}

		private bool hideSelection = true;
		[DefaultValue(true)]
		public bool HideSelection {
			get => hideSelection;
			set {
				if (value != hideSelection) {
					hideSelection = value;
					Invalidate();
				}
			}
		}
		private bool UpdateEquation(byte[] newEquation, int newSelectionStart) {

			// Only allow the equation to be updated if it's valid
			if (!Validate(newEquation, out _)) {
				return false;
			}

			// Check if the equation changed
			var equationChanged = true;
			if (newEquation.Length == equation.Length) {
				equationChanged = false;
				for (int i = 0; i < newEquation.Length; ++i) {
					if (newEquation[i] != equation[i]) {
						equationChanged = true;
						break;
					}
				}
			}

			// Check if the selection changed
			var selectionChanged = newSelectionStart != selectionStart;

			// Update members
			if (equationChanged) {
				if (equation.Length != newEquation.Length) {
					Array.Resize(ref equation, newEquation.Length);
				}
				Array.Copy(newEquation, equation, equation.Length);
			}
			if (selectionChanged) selectionStart = newSelectionStart;

			// Invalidate if required
			if (equationChanged || selectionChanged) {
				scrollToCaretPending = true;
				Invalidate();
			}

			// Trigger events
			if (equationChanged) OnEquationChanged(new EventArgs());
			if (selectionChanged) OnSelectionChanged(new EventArgs());

			return true;

		}

		#endregion

		#region Constructor

		public EquationEditor() {
			InitializeComponent();
			SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.OptimizedDoubleBuffer, true);
		}

		#endregion

		#region Painting

		Pen caretPen;
		Pen shapePen;
		Pen placeholderPen;
		Brush textBrush;

		private void PrepareTools() {
			if (caretPen == null) {
				caretPen = new Pen(ForeColor);
			}
			if (shapePen == null) {
				shapePen = new Pen(ForeColor);
			}
			if (placeholderPen == null) {
				placeholderPen = new Pen(ForeColor);
			}
			if (textBrush == null) {
				textBrush = new SolidBrush(ForeColor);
			}
		}

		private RectangleF Draw(Graphics graphics, PointF origin, ref int index, int end = -1, bool draw = true, List<TextBounds> textBounds = null) {

			if (draw) PrepareTools();

			var bounds = new RectangleF(origin, SizeF.Empty);
			var lastBounds = bounds;

			var ex = graphics.MeasureString("X", Font, 0, StringFormat.GenericTypographic);

			var startIndex = index;
			if (end < 0) end = Equation.Length;

			while (index < end) {
				var token = equation[index++];
				switch (token) {
					case 0x3C: // Begin sub-equation
						var beforeEquationIndex = index;
						var beforeEquation = Draw(graphics, origin, ref index, end, false);
						var nextToken = equation[index++];
						switch (nextToken) {
							case 0xB1: // Fraction
								if (equation[index++] != 0x3C) {
									throw new InvalidOperationException();
								} else {

									// Store a cursor insertion point before the fraction line
									textBounds?.Add(new TextBounds(beforeEquationIndex - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

									// Measure the denominator
									var afterEquationIndex = index;
									var afterEquation = Draw(graphics, origin, ref index, end, false);

									// What's the total bounding size of the fraction?
									var fractionSize = new SizeF(Math.Max(beforeEquation.Width, afterEquation.Width) + ex.Width * 2, beforeEquation.Height + afterEquation.Height);
									var fractionBounds = new RectangleF(origin.X, origin.Y - beforeEquation.Height, fractionSize.Width, fractionSize.Height);

									// Redraw the numerator
									index = beforeEquationIndex;
									Draw(graphics, new PointF(origin.X + (fractionSize.Width - beforeEquation.Width) / 2, origin.Y + (origin.Y - beforeEquation.Bottom)), ref index, end, draw, textBounds);

									// Redraw the denominator
									index = afterEquationIndex;
									Draw(graphics, new PointF(origin.X + (fractionSize.Width - afterEquation.Width) / 2, origin.Y + (origin.Y - afterEquation.Top)), ref index, end, draw, textBounds);

									// Draw the fraction line
									if (draw) {
										graphics.DrawLine(shapePen, origin.X + ex.Width / 4, origin.Y, origin.X + fractionSize.Width - ex.Width / 2, origin.Y);
									}

									// Modify the total bounds and advance the origin
									lastBounds = fractionBounds;
									bounds = RectangleF.Union(bounds, fractionBounds);
									origin.X += fractionSize.Width;
								}
								break;
							case 0x8D: // Root
								if (equation[index++] != 0x3C) {
									throw new InvalidOperationException();
								} else {

									// Store a cursor insertion point at the start of the root
									textBounds?.Add(new TextBounds(beforeEquationIndex - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

									// Measure the root's contents
									var afterEquationIndex = index;
									var afterEquation = Draw(graphics, new PointF(origin.X + beforeEquation.Width + ex.Width / 2, origin.Y), ref index, end, false);

									// Draw the lines around the root's contents before adjusting them
									if (draw) {
										graphics.DrawLines(shapePen, new[] {
											new PointF(afterEquation.Left - ex.Width / 2, afterEquation.Bottom - ex.Width / 4),
											new PointF(afterEquation.Left - ex.Width / 4, afterEquation.Bottom),
											new PointF(afterEquation.Left - ex.Width / 4, afterEquation.Y),
											new PointF(afterEquation.Right, afterEquation.Y),
										});
									}

									// How far do we need to raise the equation before the root sign?

									// Align the origin of before with the top of the after equation,
									// or the bottom of before with origin of after, whichever is higher (smaller Y)
									var raiseTheRoot = Math.Min(afterEquation.Top - origin.Y, origin.Y - beforeEquation.Bottom);

									// Reposition the before equation
									beforeEquation.Y += raiseTheRoot;

									// The root's contents needs some extra space above and below for the root sign
									afterEquation.Y -= ex.Height / 4;
									afterEquation.Height += ex.Height / 2;
									afterEquation.Width += ex.Width / 2;

									// Redraw before the root
									index = beforeEquationIndex;
									Draw(graphics, new PointF(beforeEquation.X, origin.Y + raiseTheRoot), ref index, end, draw, textBounds);

									// Redraw after the root
									index = afterEquationIndex;
									Draw(graphics, new PointF(afterEquation.X, origin.Y), ref index, end, draw, textBounds);

									// Compute the outer root bounds
									var rootBounds = RectangleF.Union(beforeEquation, afterEquation);

									// Modify the total bounds and advance the origin
									lastBounds = rootBounds;
									bounds = RectangleF.Union(bounds, rootBounds);
									origin.X += rootBounds.Width;
								}
								break;
							default:
								// Generic sub-expression, so render in one go
								if (draw) {
									index = beforeEquationIndex;
									Draw(graphics, origin, ref index, end, draw, textBounds);
								}
								// Modify the total bounds and advance the origin
								bounds = RectangleF.Union(bounds, beforeEquation);
								lastBounds = beforeEquation;
								origin.X += beforeEquation.Width;
								break;
						}
						break;
					case 0x3D: // End sub-equation
						// If we haven't drawn anything, it's a placeholder
						if (index == startIndex + 1) {
							var placeholderSize = ex;
							var placeholderBounds = new RectangleF(origin.X, origin.Y - placeholderSize.Height / 2, placeholderSize.Width, placeholderSize.Height);
							if (draw) {
								graphics.DrawRectangle(placeholderPen, placeholderBounds.X + ex.Width / 4, placeholderBounds.Y + ex.Height / 4, placeholderBounds.Width / 2, placeholderBounds.Height / 2);
							}

							// Store text bounds for selection/editing
							textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

							//lastBounds = placeholderBounds;
							bounds = RectangleF.Union(bounds, placeholderBounds);
							origin.X += placeholderSize.Width;

						} else {
							// Store text bounds for selection/editing
							textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));
						}
						goto finished;
					case 0xFF: // End of equation
						// Mark the insertion point at the end of the equation
						textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));
						// If it's an empty equation, set a minimum height at least
						if (index == startIndex + 1) {
							bounds = RectangleF.Union(bounds, new RectangleF(origin.X, origin.Y - ex.Height / 2, 0, ex.Height));
						}
						goto finished;
					case 0xBB: // Open bracket
						var openBracketIndex = index - 1;

						// Try to find the closing bracket index
						var closeBracketIndex = FindBracketEnd(openBracketIndex);

						if (closeBracketIndex < end && equation[closeBracketIndex] == 0xBA && closeBracketIndex != openBracketIndex + 1) {

							// Store text bounds before opening (
							textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

							// First with drawing disabled pass to measure the content inside the brackets
							index = openBracketIndex + 1;
							var insideBrackets = Draw(graphics, origin, ref index, closeBracketIndex, false);
							insideBrackets.Width += ex.Width * 2;

							// Redraw the bracketed content for real
							index = openBracketIndex + 1;
							Draw(graphics, new PointF(origin.X + ex.Width, origin.Y), ref index, closeBracketIndex, draw, textBounds);

							if (draw) {
								if (insideBrackets.Height > ex.Height * 1.25f) {
									var drawnBracketsBounds = new RectangleF(insideBrackets.X + ex.Width / 2, insideBrackets.Y + ex.Height / 4, insideBrackets.Width - ex.Width, insideBrackets.Height - ex.Height / 2);
									graphics.DrawArc(shapePen, new RectangleF(drawnBracketsBounds.X, drawnBracketsBounds.Y, ex.Width, drawnBracketsBounds.Height), 90, 180);
									graphics.DrawArc(shapePen, new RectangleF(drawnBracketsBounds.Right - ex.Width, drawnBracketsBounds.Y, ex.Width, drawnBracketsBounds.Height), -90, 180);
								} else {
									// Draw two brackets as text
									var brackets = "()";
									for (var bracketSide = 0; bracketSide < 2; ++bracketSide) {
										var bracketCharacter = brackets[bracketSide].ToString();
										var bracketSize = graphics.MeasureString(bracketCharacter, Font, 0, StringFormat.GenericTypographic);
										graphics.DrawString(bracketCharacter, Font, textBrush, origin.X + (insideBrackets.Width - ex.Width) * bracketSide, origin.Y - bracketSize.Height / 2, StringFormat.GenericTypographic);
									}

								}
							}

							// Update the bounds for the bracket content
							lastBounds = insideBrackets;
							bounds = RectangleF.Union(bounds, insideBrackets);

							// Move past the close bracket
							index = closeBracketIndex + 1;
							origin.X += insideBrackets.Width;

							// Store text bounds before closing )
							textBounds?.Add(new TextBounds(closeBracketIndex, new RectangleF(origin.X - ex.Width, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

						} else {
							// Could not match the closing bracket, so draw as a regular character
							goto default;
						}
						break;
					case 0x89: // ^power
					case 0x92: // 10^
					case 0x93: // e^
						if (equation[index] != 0x3C) {
							goto default;
						} else {

							// Store the bounds for the base of the power, e.g. the 10 or e symbol.
							var powerBaseBounds = lastBounds;

							// Draw the base of the power
							var powerBase = Symbols.FromPlainText(Tokeniser.GetString(equation, index - 1, 1)).TrimEnd('^');
							if (powerBase.Length > 0) {
								var powerBaseSize = graphics.MeasureString(powerBase, Font, 0, StringFormat.GenericTypographic);
								powerBaseBounds = new RectangleF(origin.X, origin.Y - powerBaseSize.Height / 2, powerBaseSize.Width, powerBaseSize.Height);
								if (draw) {
									graphics.DrawString(powerBase, Font, textBrush, origin.X, origin.Y - powerBaseSize.Height / 2, StringFormat.GenericTypographic);
								}
								// Store text bounds for selection/editing
								textBounds?.Add(new TextBounds(index - 1, powerBaseBounds));

								// Advance bounds
								origin.X += powerBaseBounds.Width;
								bounds = RectangleF.Union(bounds, powerBaseBounds);

							} else {

								// Still store text bounds for selection/editing
								textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

								// If we're right at the start, insert a placeholder power base
								if (index == startIndex + 1) {

									var placeholderSize = ex;
									var placeholderBounds = new RectangleF(origin.X, origin.Y - placeholderSize.Height / 2, placeholderSize.Width, placeholderSize.Height);

									if (draw) {
										graphics.DrawRectangle(placeholderPen, placeholderBounds.X + ex.Width / 4, placeholderBounds.Y + ex.Height / 4, placeholderBounds.Width / 2, placeholderBounds.Height / 2);
									}

									powerBaseBounds = placeholderBounds;
									origin.X += ex.Width;
								}
							}

							// Moved into the subexpression
							++index;

							// Measure the power argument
							var powerEquationIndex = index;
							var powerBounds = Draw(graphics, origin, ref index, end, false);

							// Align the bottom edge of the power with the top edge of the previous bounds, plus an overlap of half an x-height.
							var powerOverlap = ex.Height / 2;
							var powerOffset = (powerBaseBounds.Top - powerBounds.Bottom) + powerOverlap;
							powerBounds.Y += powerOffset;

							// Reset and draw
							index = powerEquationIndex;
							Draw(graphics, new PointF(origin.X, origin.Y + powerOffset), ref index, end, draw, textBounds);

							// Advance bounds
							lastBounds = powerBounds;
							bounds = RectangleF.Union(bounds, powerBounds);
							origin.X += powerBounds.Width;

						}
						break;
					case 0xA1: // square root
						if (equation[index] != 0x3C) {
							goto default;
						} else {

							// Store text bounds for selection/editing
							textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

							// Moved into the subexpression
							++index;

							// Measure the root argument
							var rootEquationIndex = index;
							var rootBounds = Draw(graphics, origin, ref index, end, false);

							// Allow an extra ex width for the root symbol
							origin.X += ex.Width * 3 / 4;
							rootBounds.Width += ex.Width;

							// Reset and draw
							index = rootEquationIndex;
							Draw(graphics, origin, ref index, end, draw, textBounds);

							// Draw lines around expression
							if (draw) {
								graphics.DrawLines(shapePen, new[] {
									new PointF(rootBounds.Left, rootBounds.Bottom - ex.Width / 4),
									new PointF(rootBounds.Left + ex.Width / 4, rootBounds.Bottom),
									new PointF(rootBounds.Left + ex.Width / 4, rootBounds.Y),
									new PointF(rootBounds.Right, rootBounds.Y),
								});
							}

							// Allow an extra half ex height
							rootBounds.Height += ex.Height / 2;
							rootBounds.Y -= ex.Height / 4;

							// Advance bounds
							lastBounds = rootBounds;
							bounds = RectangleF.Union(bounds, rootBounds);
							origin.X += rootBounds.Width;
						}
						break;
					case 0xA3: // |abs|
						if (equation[index] != 0x3C) {
							goto default;
						} else {

							// Store text bounds before opening |
							textBounds?.Add(new TextBounds(index - 1, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));

							// Moved into the subexpression
							++index;

							// Measure the abs argument
							var absEquationIndex = index;
							var absBounds = Draw(graphics, origin, ref index, end, false);

							// Allow an extra ex width for |lines| either side
							absBounds.Width += ex.Width;
							origin.X += ex.Width / 2;

							// Reset and draw
							index = absEquationIndex;
							Draw(graphics, origin, ref index, end, draw, textBounds);

							// Draw |lines| around expression
							if (draw) {
								graphics.DrawLine(shapePen, absBounds.Left + ex.Width / 4, absBounds.Top + ex.Height / 6, absBounds.Left + ex.Width / 4, absBounds.Bottom - ex.Height / 6);
								graphics.DrawLine(shapePen, absBounds.Right - ex.Width / 4, absBounds.Top + ex.Height / 6, absBounds.Right - ex.Width / 4, absBounds.Bottom - ex.Height / 6);
							}

							// Advance bounds
							lastBounds = absBounds;
							bounds = RectangleF.Union(bounds, absBounds);
							origin.X += absBounds.Width;

							// Store text bounds after closing |
							textBounds?.Add(new TextBounds(index, new RectangleF(origin.X, origin.Y - ex.Height / 2, ex.Width, ex.Height)));
						}
						break;
					default:

						var detokenised = Symbols.FromPlainText(Tokeniser.GetString(equation, index - 1, 1));
						var detokenisedSize = graphics.MeasureString(detokenised, Font, 0, StringFormat.GenericTypographic);
						var detokenisedBounds = new RectangleF(origin.X, origin.Y - detokenisedSize.Height / 2, detokenisedSize.Width, detokenisedSize.Height);

						// Store text bounds for selection/editing
						textBounds?.Add(new TextBounds(index - 1, detokenisedBounds));

						var drawOrigin = origin;

						// Special case: align superscripts to top of preceding bounds
						switch (token) {
							case 0x86: // ^-1
							case 0x87: // ^2
								if (index == startIndex + 1) {
									// If it's right at the start of an expression, draw a placeholder
									var placeholderSize = ex;
									var placeholderBounds = new RectangleF(origin.X, origin.Y - placeholderSize.Height / 2, placeholderSize.Width, placeholderSize.Height);
									if (draw) {
										graphics.DrawRectangle(placeholderPen, placeholderBounds.X + ex.Width / 4, placeholderBounds.Y + ex.Height / 4, placeholderBounds.Width / 2, placeholderBounds.Height / 2);
										drawOrigin.X += ex.Width;
									}
									detokenisedBounds.Width += ex.Width;
								}
								detokenisedBounds = RectangleF.Union(detokenisedBounds, new RectangleF(detokenisedBounds.X, lastBounds.Y, detokenisedBounds.Width, lastBounds.Height));
								break;
						}

						if (draw) {
							graphics.DrawString(detokenised, Font, textBrush, drawOrigin.X, drawOrigin.Y - detokenisedBounds.Height / 2, StringFormat.GenericTypographic);
						}

						lastBounds = detokenisedBounds;
						bounds = RectangleF.Union(bounds, detokenisedBounds);
						origin.X += detokenisedBounds.Width;
						break;
				}
			}
			finished:;
			return bounds;
		}

		private RectangleF Draw(Graphics graphics, bool draw = true, List<TextBounds> textBounds = null) {

			// Set graphics drawing mode
			graphics.SmoothingMode = SmoothingMode.HighQuality;

			// Initial draw to get bounds
			int index = 0;
			var bounds = Draw(graphics, new PointF(-Padding.Left, -Padding.Top), ref index, -1, false);

			// Reset and redraw for real
			index = 0;
			var drawBounds = Draw(graphics, new PointF(AutoScrollPosition.X - bounds.X, AutoScrollPosition.Y - bounds.Y), ref index, -1, draw, textBounds);

			// Adjust for right/bottom padding
			drawBounds.Width += Padding.Right;
			drawBounds.Height += Padding.Bottom;

			return drawBounds;
		}

		protected override void OnPaint(PaintEventArgs e) {

			PrepareTools();
			e.Graphics.Clear(BackColor);

			var textBounds = new List<TextBounds>(equation.Length);
			var drawBounds = Draw(e.Graphics, true, textBounds);

			// Update the scroll size
			var scrollSize = new Size((int)Math.Ceiling(drawBounds.Width), (int)Math.Ceiling(drawBounds.Height));
			var scrollSizeChanged = AutoScrollMinSize != scrollSize;
			if (scrollSizeChanged) {
				AutoScrollMinSize = scrollSize;
				scrollToCaretPending = true;
			}

			if (textBounds.Count > 0 && (Focused || !HideSelection || scrollToCaretPending)) {
				textBounds.Sort((a, b) => Math.Abs(a.Index - selectionStart).CompareTo(Math.Abs(b.Index - selectionStart)));
				var caretBounds = textBounds[0].Bounds;

				if (Focused || !HideSelection) {
					e.Graphics.SmoothingMode = SmoothingMode.None;
					e.Graphics.DrawLine(caretPen, caretBounds.Left, caretBounds.Top, caretBounds.Left, caretBounds.Bottom);
				}

				var caret = caretBounds;
				caret.Offset(-caretBounds.Width / 2, 0f);
				if (scrollToCaretPending) ScrollToCaret(caret);
			}

			if (scrollSizeChanged) {
				Invalidate();
			}

			scrollToCaretPending = false;

		}

		#endregion

		#region Token Utilities

		static bool IsOperatorTokenWithOneSubexpression(byte token) {
			switch (token) {
				case 0x89: // ^
				case 0x92: // 10^
				case 0x93: // e^
				case 0xA1: // sqrt
				case 0xA3: // |abs|
					return true;
				default:
					return false;
			}
		}

		static bool IsOperatorTokenWithTwoSubexpressions(byte token) {
			switch (token) {
				case 0xB1: // fraction
				case 0x8D: // root
					return true;
				default:
					return false;
			}
		}

		static bool IsOperandBreakingToken(byte token) {
			switch (token) {
				case 0x3C: // subexpression start
				case 0x3D: // subexpression end
				case 0xB2: // *
				case 0xB3: // /
				case 0xB4: // +
				case 0xB5: // -
				case 0xBA: // )
				case 0xBB: // (
				case 0xBE: // ,
				case 0xC5: // =
				case 0xFF:
					return true;
				default:
					return false;
			}
		}

		static bool IsOperatorTokenCannotFollowSubexpression(byte token) {
			switch (token) {
				case 0x86: // ^-1
				case 0x87: // ^2
				case 0x89: // ^
					return true;
				default:
					return false;
			}
		}

		static bool IsSpecialFunctionToken(byte token) {
			switch (token) {
				case 0x3C: // subexpression start
				case 0x3D: // subexpression end
				case 0x89: // ^
				case 0x8D: // root
				case 0x92: // 10^
				case 0x93: // e^
				case 0xA1: // sqrt
				case 0xA3: // |abs|
				case 0xB1: // fraction
				case 0xFF: // end of expression
					return true;
				default:
					return false;
			}
		}

		#endregion

		#region Range Utilities

		static int FindSubexpressionEnd(byte[] equation, int subexpressionStart) {
			if (equation[subexpressionStart] != 0x3C) return -1;
			var subexpressionEnd = subexpressionStart;
			var subexpressionDepth = 0;
			while (subexpressionEnd < equation.Length) {
				if (equation[subexpressionEnd] == 0x3C) {
					++subexpressionDepth;
				} else if (equation[subexpressionEnd] == 0x3D) {
					--subexpressionDepth;
					if (subexpressionDepth <= 0) break;
				}
				++subexpressionEnd;
			}
			if (subexpressionDepth == 0 && subexpressionEnd < equation.Length) {
				return subexpressionEnd;
			} else {
				return -1;
			}
		}

		int FindSubexpressionEnd(int subexpressionStart) {
			return FindSubexpressionEnd(equation, subexpressionStart);
		}

		static int FindSubexpressionStart(byte[] equation, int subexpressionEnd) {
			if (equation[subexpressionEnd] != 0x3D) return -1;
			var subexpressionStart = subexpressionEnd;
			var subexpressionDepth = 0;
			while (subexpressionStart >= 0) {
				if (equation[subexpressionStart] == 0x3D) {
					++subexpressionDepth;
				} else if (equation[subexpressionStart] == 0x3C) {
					--subexpressionDepth;
					if (subexpressionDepth <= 0) break;
				}
				--subexpressionStart;
			}
			if (subexpressionDepth == 0 && subexpressionStart >= 0) {
				return subexpressionStart;
			} else {
				return -1;
			}
		}

		int FindSubexpressionStart(int subexpressionEnd) {
			return FindSubexpressionStart(equation, subexpressionEnd);
		}

		int FindBracketEnd(int bracketStart) {
			if (equation[bracketStart] != 0xBB) return -1;
			var bracketEnd = bracketStart;
			var bracketDepth = 0;
			while (bracketEnd < equation.Length) {
				if (equation[bracketEnd] == 0xBB) {
					++bracketDepth;
				} else if (equation[bracketEnd] == 0xBA) {
					--bracketDepth;
					if (bracketDepth <= 0) break;
				} else if (equation[bracketEnd] == 0x3D || equation[bracketEnd] == 0xFF) {
					return bracketEnd - 1;
				} else if (equation[bracketEnd] == 0x3C) {
					var subexpressionEnd = FindSubexpressionEnd(bracketEnd);
					if (subexpressionEnd < 0) {
						return equation.Length - 1;
					} else {
						bracketEnd = subexpressionEnd;
					}
				}
				++bracketEnd;
			}
			if (bracketDepth == 0 && bracketEnd < equation.Length) {
				return bracketEnd;
			} else {
				return equation.Length - 1;
			}
		}

		int FindBracketStart(int bracketEnd) {
			if (equation[bracketEnd] != 0xBA) return -1;
			var bracketStart = bracketEnd;
			var bracketDepth = 0;
			while (bracketStart >= 0) {
				if (equation[bracketStart] == 0xBA) {
					++bracketDepth;
				} else if (equation[bracketStart] == 0xBB) {
					--bracketDepth;
					if (bracketDepth <= 0) break;
				} else if (equation[bracketStart] == 0x3C) {
					return bracketStart + 1;
				} else if (equation[bracketStart] == 0x3D) {
					var subexpressionStart = FindSubexpressionStart(bracketStart);
					if (subexpressionStart < 0) {
						return 0;
					} else {
						bracketStart = subexpressionStart;
					}
				}
				--bracketStart;
			}
			if (bracketDepth == 0 && bracketStart >= 0) {
				return bracketStart;
			} else {
				return -1;
			}
		}

		int FindOperandEnd(int operandStart) {
			var operandEnd = operandStart;
			while (operandEnd < equation.Length) {
				if (equation[operandEnd] == 0x3C) {
					var subexpressionEnd = FindSubexpressionEnd(operandEnd);
					if (subexpressionEnd < 0) {
						return operandEnd;
					} else if (subexpressionEnd >= equation.Length - 1) {
						return subexpressionEnd;
					} else {
						operandEnd = subexpressionEnd + 1;
					}
				} else if (equation[operandEnd] == 0xBB) {
					var bracketEnd = FindBracketEnd(operandEnd);
					if (bracketEnd < 0) {
						return operandEnd;
					} else if (bracketEnd >= equation.Length - 1) {
						return bracketEnd;
					} else {
						operandEnd = bracketEnd + 1;
					}
				} else if (IsOperandBreakingToken(equation[operandEnd])) {
					return operandEnd;
				} else if (operandEnd == equation.Length - 1) {
					return operandEnd;
				} else {
					++operandEnd;
				}
			}
			return equation.Length - 1;
		}

		int FindOperandStart(int operandEnd) {
			var operandStart = operandEnd;
			while (operandStart > 0) {
				if (equation[operandStart - 1] == 0x3D) {
					var subexpressionStart = FindSubexpressionStart(operandStart - 1);
					if (subexpressionStart < 0) {
						return operandStart;
					} else if (subexpressionStart < 1) {
						return subexpressionStart;
					} else {
						operandStart = subexpressionStart;
					}
				} else if (equation[operandStart - 1] == 0xBA) {
					var bracketStart = FindBracketStart(operandStart - 1);
					if (bracketStart < 0) {
						return operandStart;
					} else if (bracketStart < 1) {
						return bracketStart;
					} else {
						operandStart = bracketStart;
					}
				} else if (IsOperandBreakingToken(equation[operandStart - 1])) {
					return operandStart;
				} else {
					--operandStart;
				}
			}
			return 0;
		}

		#endregion

		#region Selection

		private List<TextBounds> GetTextBounds() {
			using (var graphics = CreateGraphics()) {
				var textBounds = new List<TextBounds>(equation.Length);
				Draw(graphics, false, textBounds);
				return textBounds;
			}
		}

		private int GetTokenIndexFromPosition(Point pt) {
			var textBounds = GetTextBounds();
			if (textBounds.Count > 0) {
				textBounds.Sort((a, b) => {
					var ao = new RectangleF(a.Bounds.X - pt.X, a.Bounds.Y - pt.Y, a.Bounds.Width, a.Bounds.Height);
					var bo = new RectangleF(b.Bounds.X - pt.X, b.Bounds.Y - pt.Y, b.Bounds.Width, b.Bounds.Height);
					return (ao.Left * ao.Left + ao.Top * ao.Top /*+ ao.Right * ao.Right*/ + ao.Bottom * ao.Bottom).CompareTo(bo.Left * bo.Left + bo.Top * bo.Top /*+ bo.Right * bo.Right*/ + bo.Bottom * bo.Bottom);
				});
				return textBounds[0].Index;
			} else {
				return -1;
			}
		}

		private bool MoveCursorBefore(int index) {
			var bounds = GetTextBounds();
			bounds.Sort((a, b) => b.Index.CompareTo(a.Index));
			foreach (var bound in bounds) {
				if (bound.Index < index) {
					SelectionStart = bound.Index;
					return true;
				}
			}
			return false;
		}

		public bool MoveCursorLeft() {
			return MoveCursorBefore(SelectionStart);
		}

		public bool MoveCursorHome() {
			if (SelectionStart > 0) {
				// Move to the first text bound
				var bounds = GetTextBounds();
				if (bounds.Count > 0) {
					bounds.Sort((a, b) => a.Index.CompareTo(b.Index));
					if (bounds[0].Index != selectionStart) {
						SelectionStart = bounds[0].Index;
						return true;
					}
				}
			}
			return false;
		}

		public bool MoveCursorUp() {
			var previousSubexpression = SelectionStart;

			// Move one level out of the current subexpression
			var subexpressionDepth = 0;
			while (previousSubexpression > 0 && subexpressionDepth != -1) {
				switch (equation[--previousSubexpression]) {
					case 0x3C:
						--subexpressionDepth;
						break;
					case 0x3D:
						++subexpressionDepth;
						break;
				}
			}
			if (subexpressionDepth != -1) return false;

			// Find the previous two-operand operator to move before
			while (previousSubexpression > 0) {
				if (IsOperatorTokenWithTwoSubexpressions(equation[--previousSubexpression])) {
					return MoveCursorBefore(previousSubexpression);
				}
			}
			return false;
		}

		private bool MoveCursorAfter(int index) {
			var bounds = GetTextBounds();
			bounds.Sort((a, b) => a.Index.CompareTo(b.Index));
			foreach (var bound in bounds) {
				if (bound.Index > index) {
					SelectionStart = bound.Index;
					return true;
				}
			}
			return false;
		}

		public bool MoveCursorRight() {
			return MoveCursorAfter(SelectionStart);
		}

		public bool MoveCursorEnd() {
			if (SelectionStart < Equation.Length - 1) {
				// Move to the last text bound
				var bounds = GetTextBounds();
				if (bounds.Count > 0) {
					bounds.Sort((a, b) => b.Index.CompareTo(a.Index));
					if (bounds[0].Index != selectionStart) {
						SelectionStart = bounds[0].Index;
						return true;
					}
				}
			}
			return false;
		}

		public bool MoveCursorDown() {
			var nextSubexpression = SelectionStart - 1;

			// Move one level out of the current subexpression
			var subexpressionDepth = 0;
			while (nextSubexpression < equation.Length - 1 && subexpressionDepth != -1) {
				switch (equation[++nextSubexpression]) {
					case 0x3C:
						++subexpressionDepth;
						break;
					case 0x3D:
						--subexpressionDepth;
						break;
				}
			}
			if (subexpressionDepth != -1) return false;

			// Find the next two-operand operator to move after
			while (nextSubexpression < equation.Length - 1) {
				if (IsOperatorTokenWithTwoSubexpressions(equation[++nextSubexpression])) {
					return MoveCursorAfter(nextSubexpression);
				}
			}
			return false;
		}

		private bool scrollToCaretPending = false;

		private void ScrollToCaret(RectangleF caret) {

			// Find the display bounds and current scroll position
			var displayBounds = ClientRectangle;
			var scroll = AutoScrollPosition;

			// Scroll coordinates are returned as negative
			scroll.X = -scroll.X;
			scroll.Y = -scroll.Y;

			// Keep track of the original scroll value to track changes
			var originalScroll = scroll;

			// Check if scrolled off bottom
			if (caret.Bottom > displayBounds.Bottom) {
				scroll.Y += (int)Math.Ceiling(caret.Bottom - displayBounds.Bottom);
				caret.Offset(0, originalScroll.Y - scroll.Y);
			}
			// Check if scrolled off top
			if (caret.Top < displayBounds.Top) {
				scroll.Y += (int)Math.Ceiling(caret.Top - displayBounds.Top);
				caret.Offset(0, originalScroll.Y - scroll.Y);
			}
			// Check if scrolled off right
			if (caret.Right > displayBounds.Right) {
				scroll.X += (int)Math.Ceiling(caret.Right - displayBounds.Right);
				caret.Offset(originalScroll.X - scroll.X, 0);
			}
			// Check if scrolled off left
			if (caret.Left < displayBounds.Left) {
				scroll.X += (int)Math.Ceiling(caret.Left - displayBounds.Left);
				caret.Offset(originalScroll.X - scroll.X, 0);
			}

			// Clamp the scroll position
			scroll.X = Math.Min(Math.Max(scroll.X, HorizontalScroll.Minimum), HorizontalScroll.Maximum);
			scroll.Y = Math.Min(Math.Max(scroll.Y, VerticalScroll.Minimum), VerticalScroll.Maximum);

			// Has the scroll moved?
			if (scroll != originalScroll) {
				AutoScrollPosition = scroll;
				Invalidate();
			}
		}

		public void ScrollToCaret() {

			using (var g = CreateGraphics()) {
				
				var textBounds = new List<TextBounds>(equation.Length);
				var drawBounds = Draw(g, false, textBounds);

				if (textBounds.Count > 0) {

					// Find the text bounds
					textBounds.Sort((a, b) => Math.Abs(a.Index - selectionStart).CompareTo(Math.Abs(b.Index - selectionStart)));
					
					// Offset the caret
					var caret = textBounds[0].Bounds;
					caret.Offset(-caret.Width / 2, 0f);

					// Scroll
					ScrollToCaret(caret);
				}
			}
		}

		#endregion

		#region Insertion

		public bool InsertToken(byte token) {
			byte[] newEquation;

			if (IsOperatorTokenCannotFollowSubexpression(token) && selectionStart > 0 && equation[selectionStart - 1] == 0x3D) {
				// Check if the the subexpression isn't |abs| as we can follow those subexpressions
				var subexpressionStart = FindSubexpressionStart(selectionStart - 1);
				if (subexpressionStart < 1) return false;
				if (equation[subexpressionStart - 1] != 0xA3) {

					// Try to wrap the subexpression in brackets so we can add the token
					var argumentEnd = selectionStart;
					var argumentStart = FindOperandStart(argumentEnd);
					if (argumentStart < 0) return false;

					newEquation = new byte[equation.Length + 2];

					Array.Copy(equation, 0, newEquation, 0, argumentStart);
					newEquation[argumentStart + 0] = 0xBB;
					Array.Copy(equation, argumentStart, newEquation, argumentStart + 1, argumentEnd - argumentStart);
					newEquation[argumentEnd + 1] = 0xBA;
					Array.Copy(equation, argumentEnd, newEquation, argumentEnd + 2, equation.Length - argumentEnd);

					// Check the new equation validates at least
					if (!Validate(newEquation, out _)) return false;

					// Back up, in case the two-step process fails
					var oldEquation = Equation;
					var oldSelectionStart = SelectionStart;

					// Try to update the equation with the bracketed version, then insert the original token (which should now be safe to do)
					if (UpdateEquation(newEquation, argumentEnd + 2) && InsertToken(token)) {
						return true;
					} else {
						// Failed, so roll back to the old equation
						return UpdateEquation(oldEquation, oldSelectionStart);
					}
				}
			}

			if (IsOperatorTokenWithTwoSubexpressions(token)) {

				// [ op1 ] token [ op2 ]

				var argument1Start = FindOperandStart(selectionStart);
				var argument1End = selectionStart;
				var argument2Start = selectionStart;
				var argument2End = FindOperandEnd(selectionStart);

				newEquation = new byte[equation.Length + 5];

				Array.Copy(equation, 0, newEquation, 0, argument1Start);
				newEquation[argument1Start + 0] = 0x3C;

				Array.Copy(equation, argument1Start, newEquation, argument1Start + 1, argument1End - argument1Start);

				newEquation[argument1End + 1] = 0x3D;

				newEquation[argument2Start + 2] = token;
				newEquation[argument2Start + 3] = 0x3C;

				Array.Copy(equation, argument2Start, newEquation, argument2Start + 4, argument2End - argument2Start);

				newEquation[argument2End + 4] = 0x3D;

				Array.Copy(equation, argument2End, newEquation, argument2End + 5, equation.Length - argument2End);

				return UpdateEquation(newEquation, argument2Start + 4);

			} else if (IsOperatorTokenWithOneSubexpression(token)) {

				// token [ op ]

				var argumentStart = selectionStart;
				var argumentEnd = FindOperandEnd(selectionStart);

				newEquation = new byte[equation.Length + 3];

				Array.Copy(equation, 0, newEquation, 0, argumentStart);

				newEquation[argumentStart + 0] = token;
				newEquation[argumentStart + 1] = 0x3C;

				Array.Copy(equation, argumentStart, newEquation, argumentStart + 2, argumentEnd - argumentStart);

				newEquation[argumentEnd + 2] = 0x3D;

				Array.Copy(equation, argumentEnd, newEquation, argumentEnd + 3, equation.Length - argumentEnd);

				return UpdateEquation(newEquation, argumentStart + 2);
			} else {

				// token

				newEquation = new byte[equation.Length + 1];

				Array.Copy(equation, 0, newEquation, 0, selectionStart);
				newEquation[selectionStart] = token;
				Array.Copy(equation, selectionStart, newEquation, selectionStart + 1, equation.Length - selectionStart);

				return UpdateEquation(newEquation, selectionStart + 1);
			}
		}

		#endregion

		#region Deletion

		public bool DeleteToken(bool backwards = false) {

			// To build up the new equation
			byte[] newEquation;

			// Find the token to remove
			var toRemove = selectionStart;
			if (backwards) --toRemove;

			// Check it's in range
			if (toRemove < 0 || toRemove >= equation.Length) return false;

			// Are we backspacing at the start of a subexpression, or deleting at the end of a subexpression?
			if ((equation[toRemove] == 0x3C && backwards) || (equation[toRemove] == 0x3D && toRemove < equation.Length - 2 && equation[toRemove + 2] == 0x3C && !backwards)) {

				var subexpressionStart = toRemove;

				// If deleting forwards, we need to make sure we're on the other side of the potential operator
				if (!backwards) subexpressionStart += 2;

				// Find the matching end of the subexpression
				var subexpressionEnd = FindSubexpressionEnd(subexpressionStart);

				// Did we find the matching end and is there an operator before the subexpression?
				if (subexpressionStart >= 1 && subexpressionEnd > subexpressionStart) {
					if (IsOperatorTokenWithOneSubexpression(equation[subexpressionStart - 1])) {

						// We can remove an operator byte and two bytes surrounding the subexpression
						newEquation = new byte[equation.Length - 3];
						Array.Copy(equation, 0, newEquation, 0, subexpressionStart - 1);
						Array.Copy(equation, subexpressionStart + 1, newEquation, subexpressionStart - 1, subexpressionEnd - subexpressionStart - 1);
						Array.Copy(equation, subexpressionEnd + 1, newEquation, subexpressionEnd - 2, equation.Length - subexpressionEnd - 1);

						return UpdateEquation(newEquation, subexpressionStart - 1);
					} else if (IsOperatorTokenWithTwoSubexpressions(equation[subexpressionStart - 1]) && subexpressionStart > 2 && equation[subexpressionStart - 2] == 0x3D) {
						// Work backwards to find the subexpression before the fraction bar/root sign
						
						var precedingSubexpressionStart = FindSubexpressionStart(subexpressionStart - 2);
						if (precedingSubexpressionStart >= 0) {
							// Remove the central fraction bar/root sign, as well as the surrounding subexpression marks
							newEquation = new byte[equation.Length - 5];

							Array.Copy(equation, 0, newEquation, 0, precedingSubexpressionStart);
							Array.Copy(equation, precedingSubexpressionStart + 1, newEquation, precedingSubexpressionStart, subexpressionStart - precedingSubexpressionStart - 3);
							Array.Copy(equation, subexpressionStart + 1, newEquation, subexpressionStart - 3, subexpressionEnd - subexpressionStart - 1);
							Array.Copy(equation, subexpressionEnd + 1, newEquation, subexpressionEnd - 4, equation.Length - subexpressionEnd - 1);

							return UpdateEquation(newEquation, subexpressionStart - 3);
						}
					}
				}
			}

			// Are we deleting an operator token that has a single operand?
			if (!backwards && IsOperatorTokenWithOneSubexpression(equation[toRemove]) && toRemove < equation.Length - 2 && equation[toRemove + 1] == 0x3C) {

				// Find the end of the subexpression
				var subexpressionStart = toRemove + 1;
				var subexpressionEnd = FindSubexpressionEnd(subexpressionStart);

				if (subexpressionEnd < equation.Length && subexpressionEnd > subexpressionStart) {

					// We can remove an operator byte and two bytes surrounding the subexpression
					newEquation = new byte[equation.Length - 3];
					Array.Copy(equation, 0, newEquation, 0, subexpressionStart - 1);
					Array.Copy(equation, subexpressionStart + 1, newEquation, subexpressionStart - 1, subexpressionEnd - subexpressionStart - 1);
					Array.Copy(equation, subexpressionEnd + 1, newEquation, subexpressionEnd - 2, equation.Length - subexpressionEnd - 1);

					return UpdateEquation(newEquation, subexpressionStart - 1);

				}
			}

			// Check for special function tokens as these can't be simply deleted
			if (IsSpecialFunctionToken(equation[toRemove])) {
				if (backwards) {
					MoveCursorLeft();
				} else {
					MoveCursorRight();
				}
				return false;
			}

			// Does the token being removed separate a subexpression and a power that can't immediately follow a subexpression?
			if (toRemove > 0 && toRemove < equation.Length - 1 && equation[toRemove - 1] == 0x3D && IsOperatorTokenCannotFollowSubexpression(equation[toRemove + 1])) {
				// Check if the the subexpression isn't |abs| as we can follow those subexpressions
				var subexpressionEnd = toRemove - 1;
				var subexpressionStart = FindSubexpressionStart(subexpressionEnd);
				if (subexpressionStart < 1) return false;
				if (equation[subexpressionStart - 1] != 0xA3) {

					// Check the user isn't trying to just delete a )
					if (equation[toRemove] == 0xBA) {
						// On the calculator, this displays an "ERROR 11: [Cannot delete]" dialog box.
						// If we don't bail out here it'll wrap the expression in another set of brackets,
						// then delete one from the right, which looks silly.
						return false;
					}

					// Try to wrap the subexpression in brackets so we can add the token
					var argumentEnd = toRemove;
					var argumentStart = FindOperandStart(argumentEnd);
					if (argumentStart < 0) return false;

					// Only +1 as it's +2 for the () and -1 for the token being deleted
					newEquation = new byte[equation.Length + 1];

					Array.Copy(equation, 0, newEquation, 0, argumentStart);
					newEquation[argumentStart] = 0xBB;
					Array.Copy(equation, argumentStart, newEquation, argumentStart + 1, argumentEnd - argumentStart);
					newEquation[argumentEnd + 1] = 0xBA;
					Array.Copy(equation, argumentEnd + 1, newEquation, argumentEnd + 2, equation.Length - argumentEnd - 1);

					return UpdateEquation(newEquation, argumentEnd + 2);
				}
			}

			// Just remove a single byte at the toRemove position
			newEquation = new byte[equation.Length - 1];
			Array.Copy(equation, 0, newEquation, 0, toRemove);
			Array.Copy(equation, toRemove + 1, newEquation, toRemove, equation.Length - toRemove - 1);

			return UpdateEquation(newEquation, toRemove);
		}

		#endregion

		#region Key Handling

		protected override bool IsInputKey(Keys keyData) {
			switch (keyData) {
				case Keys.Left:
				case Keys.Right:
				case Keys.Home:
				case Keys.End:
				case Keys.Up:
				case Keys.Down:
					return true;
				default:
					return base.IsInputKey(keyData);
			}
		}

		protected override void OnKeyDown(KeyEventArgs e) {
			switch (e.KeyData) {
				case Keys.Left:
					e.Handled = MoveCursorLeft();
					break;
				case Keys.Right:
					e.Handled = MoveCursorRight();
					break;
				case Keys.Home:
					e.Handled = MoveCursorHome();
					break;
				case Keys.End:
					e.Handled = MoveCursorEnd();
					break;
				case Keys.Up:
					e.Handled = MoveCursorUp();
					break;
				case Keys.Down:
					e.Handled = MoveCursorDown();
					break;
				case Keys.E | Keys.Control:
					e.Handled = InsertToken(0x93);
					break;
				case Keys.E | Keys.Control | Keys.Shift:
					e.Handled = InsertToken(0x92);
					break;
				case Keys.Oem2 | Keys.Control:
					e.Handled = InsertToken(0xB1);
					break;
				case Keys.D6 | Keys.Control:
					e.Handled = InsertToken(0x89);
					break;
				case Keys.Oem5 | Keys.Shift:
					e.Handled = InsertToken(0xA3);
					break;
				case Keys.R | Keys.Control:
					e.Handled = InsertToken(0xA1);
					break;
				case Keys.R | Keys.Control | Keys.Shift:
					e.Handled = InsertToken(0x8D);
					break;
				case Keys.D1 | Keys.Control:
					e.Handled = InsertToken(0x86);
					break;
				case Keys.D2 | Keys.Control:
					e.Handled = InsertToken(0x87);
					break;
				case Keys.Back:
					e.Handled = DeleteToken(true);
					break;
				case Keys.Delete:
					e.Handled = DeleteToken(false);
					break;
				case Keys.C | Keys.Control:
					e.Handled = true;
					ScrollToCaret();
					break;
				case Keys.I | Keys.Control:
					e.Handled = true;
					Invalidate();
					break;
				default:
					base.OnKeyDown(e);
					break;
			}
			e.SuppressKeyPress |= e.Handled;
		}

		protected override void OnKeyPress(KeyPressEventArgs e) {
			// Somewhat hacky!
			if (Tokeniser.TryGetBytes(ProgramMode.Real, e.KeyChar.ToString(), out byte[] token, out _)) {
				foreach (var item in token) {
					if (Tokeniser.CanUseTokenInSolver(item)) {
						e.Handled |= InsertToken(item);
					}
				}
			}

			if (!e.Handled) {
				base.OnKeyPress(e);
			}
		}

		#endregion

		#region Mouse Handling

		protected override void OnMouseDown(MouseEventArgs e) {
			base.OnMouseDown(e);
			var selectionStart = GetTokenIndexFromPosition(e.Location);
			if (selectionStart >= 0) {
				SelectionStart = selectionStart;
			}
		}

		protected override void OnMouseMove(MouseEventArgs e) {
			base.OnMouseMove(e);
			if ((e.Button & MouseButtons.Left) != MouseButtons.None) {
				var selectionStart = GetTokenIndexFromPosition(e.Location);
				if (selectionStart >= 0) {
					SelectionStart = selectionStart;
				}
			}
		}

		#endregion

		#region Focus

		protected override void OnGotFocus(EventArgs e) {
			Invalidate();
			base.OnGotFocus(e);
		}

		protected override void OnLostFocus(EventArgs e) {
			Invalidate();
			base.OnLostFocus(e);
		}

		#endregion

	}
}
