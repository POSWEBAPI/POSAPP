using POSAPP.Entity;
using POSAPP.Shift;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace POSAPP
{
    // React-dashboard look & layout for the WinForms POS home screen (DPI-aware).
    //   Header  ->  7 KPI cards  ->  [Trend + Top products | Payments + Live status]
    //           ->  [Recent transactions | Low stock alerts | Quick actions]
    partial class Dashboard
    {
        // ── DPI scaling ───────────────────────────────────────────────────
        // All custom painting below is done in "logical" 96-dpi units:
        // each Paint handler calls g.ScaleTransform(S,S) and uses W/H = size / S.
        // Fonts are therefore specified in PIXELS (see PF) so they aren't scaled twice.
        // Overall size of the custom-painted dashboard. 1.0 = full size, lower = more compact.
        private const float Zoom = 0.85f;
        private float S => Math.Max(1f, DeviceDpi / 96f) * Zoom;
        private int Sx(int v) => (int)Math.Round(v * S);

        static Font PF(string name, float pt, FontStyle st = FontStyle.Regular)
            => new Font(name, pt * 96f / 72f, st, GraphicsUnit.Pixel);

        // ── React theme (same hex values as the JSX `C` object) ───────────
        static readonly Color R_Bg = ColorTranslator.FromHtml("#F7F8FB");
        static readonly Color R_Border = ColorTranslator.FromHtml("#EEF1F6");
        static readonly Color R_Text = ColorTranslator.FromHtml("#0F172A");
        static readonly Color R_Muted = ColorTranslator.FromHtml("#64748B");
        static readonly Color R_Faint = ColorTranslator.FromHtml("#94A3B8");
        static readonly Color R_Blue = ColorTranslator.FromHtml("#2563EB");
        static readonly Color R_Green = ColorTranslator.FromHtml("#16A34A");
        static readonly Color R_GreenSoft = ColorTranslator.FromHtml("#F0FDF4");
        static readonly Color R_Red = ColorTranslator.FromHtml("#DC2626");
        static readonly Color R_RedSoft = ColorTranslator.FromHtml("#FEF2F2");
        static readonly Color R_Amber = ColorTranslator.FromHtml("#D97706");
        static readonly Color R_AmberSoft = ColorTranslator.FromHtml("#FFFBEB");
        static readonly Color R_Purple = ColorTranslator.FromHtml("#7C3AED");
        static readonly Color R_Teal = ColorTranslator.FromHtml("#0891B2");
        static readonly Color R_Indigo = ColorTranslator.FromHtml("#4F46E5");

        static readonly Font R_PanelTitle = PF("Segoe UI", 11F, FontStyle.Bold);
        static readonly Font R_PanelSub = PF("Segoe UI", 8F);
        static readonly Font R_Lbl = PF("Segoe UI", 8F);
        static readonly Font R_Val = PF("Segoe UI", 11F, FontStyle.Bold);
        static readonly Font R_Sub = PF("Segoe UI", 7.5F);
        static readonly Font R_Tiny = PF("Segoe UI", 7.5F, FontStyle.Bold);
        static readonly Font R_Row = PF("Segoe UI", 9F);
        static readonly Font R_RowBold = PF("Segoe UI", 9F, FontStyle.Bold);
        static readonly Font R_HdrTitle = PF("Segoe UI", 14F, FontStyle.Bold);
        static readonly Font R_Donut = PF("Segoe UI", 11F, FontStyle.Bold);
        static readonly Font R_Emoji9 = PF("Segoe UI Emoji", 9F);
        static readonly Font R_Sym10 = PF("Segoe UI Symbol", 10F);

        // ── tiny drawing helpers ──────────────────────────────────────────
        // Text is drawn with TextRenderer (GDI) so it looks identical to the sidebar,
        // top bar and other WinForms controls. TextRenderer ignores Graphics transforms,
        // so the rectangle and font are converted to device pixels here.
        static readonly Dictionary<string, Font> _scaledFonts = new Dictionary<string, Font>();

        static Font ScaledFont(Font f, float k)
        {
            string key = f.FontFamily.Name + "|" + f.Size + "|" + (int)f.Style + "|" + k;
            if (!_scaledFonts.TryGetValue(key, out var sf))
            {
                sf = new Font(f.FontFamily, f.Size * k, f.Style, GraphicsUnit.Pixel);
                _scaledFonts[key] = sf;
            }
            return sf;
        }

        static void DrawText(Graphics g, string t, Font f, Color c, RectangleF r,
            StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Near)
        {
            // icon glyphs keep the GDI+ path (emoji/symbol fonts)
            if (f == R_Emoji9 || f == R_Sym10)
            {
                using var br = new SolidBrush(c);
                using var sf = new StringFormat
                {
                    Alignment = h,
                    LineAlignment = v,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap
                };
                g.DrawString(t ?? "", f, br, r, sf);
                return;
            }

            using var m = g.Transform;
            float k = m.Elements[0];
            var pts = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Bottom) };
            m.TransformPoints(pts);
            var dr = Rectangle.FromLTRB((int)Math.Round(pts[0].X), (int)Math.Round(pts[0].Y),
                                        (int)Math.Round(pts[1].X), (int)Math.Round(pts[1].Y));

            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            flags |= h == StringAlignment.Far ? TextFormatFlags.Right
                   : h == StringAlignment.Center ? TextFormatFlags.HorizontalCenter
                   : TextFormatFlags.Left;
            flags |= v == StringAlignment.Center ? TextFormatFlags.VerticalCenter
                   : v == StringAlignment.Far ? TextFormatFlags.Bottom
                   : TextFormatFlags.Top;

            TextRenderer.DrawText(g, t ?? "", ScaledFont(f, k), dr, c, flags);
        }

        static void FillRR(Graphics g, Color c, Rectangle r, int rad)
        {
            using var p = RoundRect(r, rad);
            using var b = new SolidBrush(c);
            g.FillPath(b, p);
        }

        static void PanelTitle(Graphics g, string title, string sub)
        {
            DrawText(g, title, R_PanelTitle, R_Text, new RectangleF(14, 12, 400, 18));
            if (!string.IsNullOrEmpty(sub))
                DrawText(g, sub, R_PanelSub, R_Faint, new RectangleF(14, 30, 500, 14));
        }

        static void SubHeading(Graphics g, string text, Color c, float x, float y)
            => DrawText(g, text, R_Tiny, c, new RectangleF(x, y, 200, 12));

        private TableLayoutPanel MakeRow(int height, int bottomGap, params float[] widths)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = height,
                Margin = new Padding(0, 0, 0, bottomGap),
                ColumnCount = widths.Length,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            foreach (var w in widths) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, w));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return row;
        }

        // ══════════════════════════════════════════════════════════════════
        //  REPLACES the old RebuildInner in Dashboard.Designer.cs
        // ══════════════════════════════════════════════════════════════════
        private void RebuildInner(Panel inner)
        {
            inner.Controls.Clear();
            int gap = Sx(10);
            int availH = Math.Max(Sx(480), panelContent.ClientSize.Height - panelContent.Padding.Vertical - 8);

            // data
            _dashStats = LoadDashboardStats();
            var (salesVals, salesLabels) = LoadSalesOverviewData();
            _salesChartVals = salesVals;
            _salesChartLabels = salesLabels;
            _salesChartMax = Math.Max(10m, _salesChartVals.Max() * 1.15m);

            _statAnimTimer = AnimateProgress(_statAnimTimer, v => _statAnimProgress = v,
                () => { if (_statCards != null) foreach (var sc in _statCards) sc?.Invalidate(); }, 900);

            // ── HEADER ───────────────────────────────────────────────────
            int headerH = Sx(52);
            var header = new BufferedPanel { Dock = DockStyle.Top, Height = headerH, BackColor = Color.Transparent };
            header.Paint += PaintReactHeader;

            // ── KPI ROW (7 cards) ────────────────────────────────────────
            int kpiH = Sx(70);
            var kpiRow = MakeRow(kpiH, gap, Enumerable.Repeat(100f / 7f, 7).ToArray());

            var kpis = new (string Icon, string Label, string Sub, Color Color, Func<float, string> Val)[]
            {
                ("🛒", "Sales today",   "invoiced today",   R_Blue,   p => FormatAmount(_dashStats.salesToday * (decimal)p)),
                ("📋", "Sales orders",  "invoices posted",  R_Teal,   p => ((int)(_dashStats.orderCount * p)).ToString()),
                ("⏳", "Unpaid invoices","awaiting payment", R_Amber,  p => ((int)(_dashStats.unpaidCount * p)).ToString()),
                ("↩",  "Sales returns", "refunded today",   R_Purple, p => FormatAmount(_dashStats.returnsTotal * (decimal)p)),
                ("💵", "Avg order value","per invoice",      R_Indigo, p => FormatAmount((_dashStats.orderCount > 0 ? _dashStats.salesToday / _dashStats.orderCount : 0m) * (decimal)p)),
                ("📈", "Net sales",     "sales − returns",   R_Green,  p => FormatAmount((_dashStats.salesToday - _dashStats.returnsTotal) * (decimal)p)),
                ("⚠",  "Low stock",     "items to restock",  R_Red,    p => ((int)((_lowStockData?.Count ?? 0) * p)).ToString()),
            };

            for (int i = 0; i < kpis.Length; i++)
            {
                var k = kpis[i];
                int ci = i;
                var card = MakeCard(0, 0, 0, 0);
                card.Dock = DockStyle.Fill;
                card.Margin = new Padding(i == 0 ? 0 : 3, 0, i == kpis.Length - 1 ? 0 : 3, 0);
                _statCards[i] = card;

                if (i < 4)
                {
                    card.Cursor = Cursors.Hand;
                    card.Click += (s, e) => StatCard_Click(ci);
                }

                card.Paint += (s, e) =>
                {
                    var g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
                    g.ScaleTransform(S, S);
                    float W = card.Width / S;

                    var iconRc = new Rectangle(10, 20, 28, 28);
                    FillRR(g, k.Color, iconRc, 8);
                    DrawText(g, k.Icon, R_Emoji9, Color.White, iconRc, StringAlignment.Center, StringAlignment.Center);

                    float x = 46, w = Math.Max(10, W - x - 6);
                    DrawText(g, k.Label, R_Lbl, R_Muted, new RectangleF(x, 7, w, 16));
                    DrawText(g, k.Val(_statAnimProgress), R_Val, R_Text, new RectangleF(x, 21, w, 20));
                    DrawText(g, k.Sub, R_Sub, R_Faint, new RectangleF(x, 43, w, 16));
                };
                kpiRow.Controls.Add(card, i, 0);
            }

            // ── ROW 1: trend + top products | payments + live status ─────
            int row1H = Math.Max(Sx(262), (int)(availH * 0.38));
            var row1 = MakeRow(row1H, gap, 60f, 40f);

            var trendCard = MakeCard(0, 0, 0, 0);
            trendCard.Dock = DockStyle.Fill;
            trendCard.Margin = new Padding(0, 0, 5, 0);
            trendCard.Paint += PaintReactTrend;
            _topProductsPanel = trendCard;                 // existing anim code invalidates this
            row1.Controls.Add(trendCard, 0, 0);

            _chartAnimTimer = AnimateProgress(_chartAnimTimer, v => _chartAnimProgress = v,
                () => trendCard.Invalidate(), 1200);
            _topProdAnimTimer = AnimateProgress(_topProdAnimTimer, v => _topProdAnimProgress = v,
                () => _topProductsPanel?.Invalidate(), 1200);

            _payCard = MakeCard(0, 0, 0, 0);               // existing anim code invalidates this
            _payCard.Dock = DockStyle.Fill;
            _payCard.Margin = new Padding(5, 0, 0, 0);
            _payCard.Paint += PaintReactPayments;
            row1.Controls.Add(_payCard, 1, 0);

            _pieAnimTimer = AnimateProgress(_pieAnimTimer, v => _pieAnimProgress = v,
                () => { _payCard?.Invalidate(); _paymentPanel?.Invalidate(); }, 1200);

            // ── ROW 2: recent transactions | low stock | quick actions ───
            int row2H = Math.Max(Sx(200), availH - headerH - kpiH - row1H - gap * 3 - Sx(20));
            var row2 = MakeRow(row2H, 0, 40f, 30f, 30f);

            var txCard = MakeCard(0, 0, 0, 0);
            txCard.Dock = DockStyle.Fill;
            txCard.Margin = new Padding(0, 0, 5, 0);
            BuildTransactionCardReact(txCard);
            row2.Controls.Add(txCard, 0, 0);

            var lowCard = MakeCard(0, 0, 0, 0);
            lowCard.Dock = DockStyle.Fill;
            lowCard.Margin = new Padding(5, 0, 5, 0);
            lowCard.Paint += PaintReactLowStock;
            row2.Controls.Add(lowCard, 1, 0);

            var qaCard = MakeCard(0, 0, 0, 0);
            qaCard.Dock = DockStyle.Fill;
            qaCard.Margin = new Padding(5, 0, 0, 0);
            BuildQuickActionsCard(qaCard);
            row2.Controls.Add(qaCard, 2, 0);

            // Dock=Top stacks last-added outermost → add bottom-to-top
            inner.Controls.Add(row2);
            inner.Controls.Add(row1);
            inner.Controls.Add(kpiRow);
            inner.Controls.Add(header);

            inner.Height = headerH + kpiH + row1H + row2H + gap * 2 + Sx(20);
        }

        // Re-uses the existing grid builder, then restyles the heading to match
        private void BuildTransactionCardReact(Panel card)
        {
            BuildTransactionCard(card);                    // creates dgvTransactions + adds old title paint
            card.Padding = new Padding(10, Sx(48), 10, 10);
            if (dgvTransactions != null)
            {
                dgvTransactions.Font = new Font("Segoe UI", 8F);
                dgvTransactions.ColumnHeadersHeight = Sx(26);
                dgvTransactions.RowTemplate.Height = Sx(26);
                dgvTransactions.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            }
            card.Paint += (s, e) =>
            {
                // paint over the old 11pt title with the React-style heading
                using var clear = new SolidBrush(Color.White);
                e.Graphics.FillRectangle(clear, 1, 1, card.Width - 2, Sx(48));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.ScaleTransform(S, S);
                PanelTitle(e.Graphics, "Recent activity", "Latest sales invoices");
            };
        }

        // ══════════════════════════════════════════════════════════════════
        //  HEADER
        // ══════════════════════════════════════════════════════════════════
        private void PaintReactHeader(object sender, PaintEventArgs e)
        {
            var p = (Control)sender;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
            g.ScaleTransform(S, S);
            float W = p.Width / S;

            const string title = "Know Today What's Happening In The Store!";
            var sz = g.MeasureString(title, R_HdrTitle);
            using (var gb = new LinearGradientBrush(new RectangleF(0, 2, sz.Width, sz.Height),
                       R_Text, R_Purple, LinearGradientMode.Horizontal))
            {
                gb.SetBlendTriangularShape(0.5f);
                g.DrawString(title, R_HdrTitle, gb, 0, 2);
            }
            DrawText(g, "✦", R_Sym10, R_Blue, new RectangleF(sz.Width + 2, 6, 24, 20));

            int hour = DateTime.Now.Hour;
            string greet = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
            const string userName = "Admin";   // swap for your logged-in user's display name
            DrawText(g, $"{greet}, {userName} — click any card below to see the details.",
                R_Lbl, R_Muted, new RectangleF(0, 34, W - 150, 16));

            bool online = _onlineCache != false;
            Color c = online ? R_Green : R_Red;
            string txt = online ? "Live Dashboard" : "Offline Mode";
            using (var b = new SolidBrush(c)) g.FillEllipse(b, W - 126, 12, 7, 7);
            DrawText(g, txt, R_RowBold, c, new RectangleF(W - 114, 6, 112, 20));
        }

        // ══════════════════════════════════════════════════════════════════
        //  PANEL: Sales trend (area+line) + Top products (bars)
        // ══════════════════════════════════════════════════════════════════
        private void PaintReactTrend(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
            g.ScaleTransform(S, S);
            int W = (int)(p.Width / S), H = (int)(p.Height / S);

            PanelTitle(g, "Sales overview — last 7 days", "Daily invoice value & top products");

            const int pad = 14;
            int top = 70, bottom = H - 14;
            int split = (int)(W * 0.58);

            SubHeading(g, "↗  DAILY VALUE", R_Blue, pad, top - 16);
            SubHeading(g, "TOP PRODUCTS", R_Teal, split + 12, top - 16);
            using (var dv = new Pen(R_Border)) g.DrawLine(dv, split, top - 14, split, bottom);

            // ---- trend chart ----
            var ch = new Rectangle(pad + 40, top + 8, split - pad - 40 - 14, bottom - top - 8 - 20);
            bool any = _salesChartVals != null && _salesChartVals.Any(v => v > 0);

            if (!any || ch.Width < 40 || ch.Height < 20)
            {
                DrawText(g, "No sales in the last 7 days", R_Row, R_Faint,
                    new RectangleF(pad, top, split - pad, bottom - top), StringAlignment.Center, StringAlignment.Center);
            }
            else
            {
                decimal max = _salesChartMax > 0 ? _salesChartMax : 100m;
                int n = _salesChartVals.Length;

                using (var grid = new Pen(Color.FromArgb(15, 15, 23, 42)))
                    for (int r = 0; r <= 4; r++)
                    {
                        int gy = ch.Bottom - (int)(r / 4.0 * ch.Height);
                        g.DrawLine(grid, ch.Left, gy, ch.Right, gy);
                        DrawText(g, (max * r / 4).ToString("N0"), R_Sub, R_Faint,
                            new RectangleF(pad, gy - 8, 36, 16), StringAlignment.Far);
                    }

                var pts = new PointF[n];
                for (int i = 0; i < n; i++)
                    pts[i] = new PointF(ch.Left + i * ch.Width / (float)(n - 1),
                                        ch.Bottom - (float)(_salesChartVals[i] / max) * ch.Height);

                for (int i = 0; i < n; i++)
                    DrawText(g, _salesChartLabels[i], R_Sub, R_Faint,
                        new RectangleF(pts[i].X - 20, ch.Bottom + 4, 40, 14), StringAlignment.Center);

                // reveal animation (left → right)
                g.SetClip(new RectangleF(ch.Left - 8, 0, (ch.Width + 16) * _chartAnimProgress, H));

                using (var area = new GraphicsPath())
                {
                    area.AddCurve(pts, 0.35f);
                    area.AddLine(pts[n - 1], new PointF(pts[n - 1].X, ch.Bottom));
                    area.AddLine(new PointF(pts[n - 1].X, ch.Bottom), new PointF(pts[0].X, ch.Bottom));
                    area.CloseFigure();
                    using var fill = new LinearGradientBrush(ch,
                        Color.FromArgb(80, R_Blue), Color.FromArgb(0, R_Blue), LinearGradientMode.Vertical);
                    g.FillPath(fill, area);
                }
                using (var line = new Pen(R_Blue, 2.5f) { LineJoin = LineJoin.Round })
                    g.DrawCurve(line, pts, 0.35f);

                using (var dot = new SolidBrush(R_Blue))
                    foreach (var pt in pts)
                        g.FillEllipse(dot, pt.X - 3.5f, pt.Y - 3.5f, 7, 7);
                g.ResetClip();
            }

            // ---- top products ----
            int x0 = split + 12, w = W - x0 - pad;
            var prods = _topProductsData ?? new List<TopSellingProductDto>();
            if (prods.Count == 0)
            {
                DrawText(g, "No product sales yet", R_Row, R_Faint,
                    new RectangleF(x0, top, w, bottom - top), StringAlignment.Center, StringAlignment.Center);
                return;
            }

            float rowH = (bottom - top) / 5f;
            for (int i = 0; i < Math.Min(5, prods.Count); i++)
            {
                float y = top + i * rowH;
                var pr = prods[i];
                DrawText(g, pr.ItemName, R_RowBold, R_Text, new RectangleF(x0, y, w - 64, 18));
                DrawText(g, $"{pr.TotalSold:N0} sold", R_Sub, R_Muted, new RectangleF(x0 + w - 64, y + 2, 64, 14), StringAlignment.Far);

                var track = new Rectangle(x0, (int)y + 21, w, 6);
                FillRR(g, R_Border, track, 3);
                int fw = (int)(w * Math.Min(100.0, pr.BarPercent) / 100.0 * _topProdAnimProgress);
                if (fw > 0)
                {
                    var fr = new Rectangle(x0, track.Y, Math.Max(fw, 6), 6);
                    using var gp = RoundRect(fr, 3);
                    using var gb = new LinearGradientBrush(fr, Color.FromArgb(103, 232, 249), R_Teal, LinearGradientMode.Horizontal);
                    g.FillPath(gb, gp);
                }
            }
        } 
        // ══════════════════════════════════════════════════════════════════
        //  PANEL: Payment methods donut + Live status pills
        // ══════════════════════════════════════════════════════════════════
        private void PaintReactPayments(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
            g.ScaleTransform(S, S);
            int W = (int)(p.Width / S), H = (int)(p.Height / S);

            PanelTitle(g, "Payment methods", "Today's total: " + (_paymentTotal ?? FormatAmount(0)));
            DrawText(g, "💳", R_Emoji9, R_Faint, new RectangleF(W - 30, 12, 20, 18));

            var slices = _paymentData ?? new List<PaymentSlice>();
            const int pad = 14;

            if (slices.Count == 0)
            {
                DrawText(g, "No payment data", R_Row, R_Faint, new RectangleF(pad, 50, W - pad * 2, 110),
                    StringAlignment.Center, StringAlignment.Center);
            }
            else
            {
                int cx = pad + 54, cy = 108, outerR = 46, innerR = 30;
                float angle = -90f, allowed = 360f * _pieAnimProgress, used = 0f;

                using (var white = new Pen(Color.White, 2f))
                    for (int i = 0; i < slices.Count; i++)
                    {
                        float full = (float)(slices[i].Percentage * 3.6);
                        float sweep = Math.Max(0, Math.Min(full, allowed - used));
                        used += full;
                        if (sweep > 0.2f)
                        {
                            using var br = new SolidBrush(_pieColors[i % _pieColors.Length]);
                            g.FillPie(br, cx - outerR, cy - outerR, outerR * 2, outerR * 2, angle, sweep);
                            g.DrawPie(white, cx - outerR, cy - outerR, outerR * 2, outerR * 2, angle, sweep);
                        }
                        angle += full;
                    }
                using (var hole = new SolidBrush(Color.White))
                    g.FillEllipse(hole, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
                DrawText(g, slices.Count.ToString(), R_Donut, R_Text, new RectangleF(cx - innerR, cy - 14, innerR * 2, 18), StringAlignment.Center);
                DrawText(g, "Methods", R_Tiny, R_Faint, new RectangleF(cx - innerR, cy + 4, innerR * 2, 12), StringAlignment.Center);

                int lx = cx + outerR + 20, ly = 62;
                for (int i = 0; i < Math.Min(6, slices.Count); i++)
                {
                    using (var b = new SolidBrush(_pieColors[i % _pieColors.Length]))
                        g.FillEllipse(b, lx, ly + 5, 7, 7);
                    DrawText(g, slices[i].Label, R_Row, ColorTranslator.FromHtml("#334155"),
                        new RectangleF(lx + 14, ly, Math.Max(20, W - lx - 76), 18));
                    DrawText(g, $"{slices[i].Percentage:F0}%", R_RowBold, R_Text,
                        new RectangleF(W - 60, ly, 46, 18), StringAlignment.Far);
                    ly += 21;
                }
            }

            // divider + live status
            int dy = 168;
            using (var pen = new Pen(R_Border)) g.DrawLine(pen, pad, dy, W - pad, dy);
            SubHeading(g, "◉  LIVE STATUS", R_Amber, pad, dy + 8);

            bool online = _onlineCache != false;
            var pills = new (string L, string V, Color C)[]
            {
                ("Network",  online ? "Online" : "Offline", online ? R_Green : R_Red),
                ("Shift",    ShiftState.IsOpen ? "Open" : "Closed", ShiftState.IsOpen ? R_Green : R_Amber),
                ("Company",  (_companyName ?? "").Trim(), R_Amber),
                ("Currency", _currencySymbol ?? "", R_Amber),
            };
            int colW = (W - pad * 2 - 8) / 2;
            for (int i = 0; i < pills.Length; i++)
            {
                int px = pad + (i % 2) * (colW + 8);
                int py = dy + 26 + (i / 2) * 27;
                var rc = new Rectangle(px, py, colW, 22);
                FillRR(g, R_AmberSoft, rc, 6);
                DrawText(g, pills[i].L, R_RowBold, R_Text, new RectangleF(px + 8, py, colW * 0.42f, 22), StringAlignment.Near, StringAlignment.Center);
                DrawText(g, pills[i].V, R_RowBold, pills[i].C, new RectangleF(px + colW * 0.40f, py, colW * 0.60f - 8, 22), StringAlignment.Far, StringAlignment.Center);
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  PANEL: Low stock alerts
        // ══════════════════════════════════════════════════════════════════
        private void PaintReactLowStock(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
            g.ScaleTransform(S, S);
            int W = (int)(p.Width / S), H = (int)(p.Height / S);    
            PanelTitle(g, "Low stock alerts", "Items needing restock");
            DrawText(g, "⚠", R_Sym10, R_Amber, new RectangleF(W - 30, 10, 20, 20));

            var items = _lowStockData ?? new List<LowStockAlertDto>();
            if (items.Count == 0)
            {
                DrawText(g, "All items are well stocked", R_Row, R_Faint,
                    new RectangleF(0, 50, W, H - 60), StringAlignment.Center, StringAlignment.Center);
                return;
            }

            int y = 58;
            foreach (var it in items)
            {
                if (y + 30 > H - 8) break;
                bool out0 = it.CurrentQty <= 0;
                string pill = out0 ? "Out of stock" : $"{it.CurrentQty:F0} left";
                int pw = out0 ? 78 : 60;

                DrawText(g, it.ItemName, R_Row, R_Text, new RectangleF(14, y, W - pw - 40, 24), StringAlignment.Near, StringAlignment.Center);
                var rc = new Rectangle(W - pw - 14, y + 3, pw, 18);
                FillRR(g, out0 ? R_RedSoft : R_AmberSoft, rc, 9);
                DrawText(g, pill, R_Tiny, out0 ? R_Red : R_Amber, rc, StringAlignment.Center, StringAlignment.Center);
                y += 32;
            }
        }
    }
}