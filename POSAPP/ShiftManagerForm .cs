using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace POSAPP.Shift
{
    /// <summary>
    /// Single screen for the whole shift lifecycle.
    ///   No shift open : enter opening float + "Open Shift" (float is saved and the shift opened in one action).
    ///   Shift open    : session summary, tender-declaration gate, "Close Shift".
    /// Hosted inside Dashboard.panelContent. It is the gate screen: while no shift is open,
    /// Dashboard keeps every other screen locked.
    /// </summary>
    public class ShiftManagerForm : Form
    {
        // ── Palette ───────────────────────────────────────────────────────
        private static readonly Color BgDark = Color.FromArgb(22, 24, 30);
        private static readonly Color PanelDark = Color.FromArgb(28, 32, 42);
        private static readonly Color CardDark = Color.FromArgb(38, 42, 54);
        private static readonly Color InputBg = Color.FromArgb(28, 32, 42);
        private static readonly Color AccGreen = Color.FromArgb(34, 197, 94);
        private static readonly Color AccBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccRed = Color.FromArgb(239, 68, 68);
        private static readonly Color AccOrange = Color.FromArgb(251, 146, 60);
        private static readonly Color TextWhite = Color.FromArgb(240, 242, 246);
        private static readonly Color TextMuted = Color.FromArgb(130, 140, 158);
        private static readonly Color TextGreen = Color.FromArgb(52, 211, 153);
        private static readonly Color Border = Color.FromArgb(50, 54, 66);

        private const int W = 580;

        // ── State ─────────────────────────────────────────────────────────
        private readonly int _companyId;
        private readonly int _userId;
        private readonly string _companyName;
        private readonly string _currencySymbol;

        /// <summary>Raised after a shift is opened or closed so the host can lock/unlock navigation.</summary>
        public event EventHandler ShiftStateChanged;

        // ── Panels ────────────────────────────────────────────────────────
        private Panel _body;
        private Panel _pnlCenter;
        private Panel _pnlOpen;
        private Panel _pnlClose;
        private Label _lblBadge;

        // ── Open controls ─────────────────────────────────────────────────
        private TextBox _txtFloat;
        private Button _btnOpenShift;

        // ── Close controls ────────────────────────────────────────────────
        private Label _lblShiftOpened, _lblShiftUser, _lblFloatVal;
        private Label _lblTxCount, _lblCashRec, _lblCardRec, _lblBankRec, _lblChangeGiven;
        private Label _lblExpectedDrawer;
        private Panel _pnlTenderStatus;
        private Label _lblTenderStatus;
        private Button _btnCloseShift;

        private System.Windows.Forms.Timer _refreshTimer;
        private bool _busy;

        // ══════════════════════════════════════════════════════════════════
        public ShiftManagerForm(int userId, int companyId, string companyName, string currencySymbol)
        {
            _userId = userId;
            _companyId = companyId;
            _companyName = companyName ?? "";
            _currencySymbol = string.IsNullOrWhiteSpace(currencySymbol) ? "P" : currencySymbol.Trim();

            InitForm();
            BuildUI();

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 10_000 };
            _refreshTimer.Tick += async (s, e) =>
            {
                if (IsDisposed || _busy) return;
                await RefreshStateAsync();
            };
            _refreshTimer.Start();

            Load += async (s, e) => { CenterColumn(); await RefreshStateAsync(); };
        }

        private void InitForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = BgDark;
            Dock = DockStyle.Fill;

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            UpdateStyles();

            FormClosed += (s, e) => { _refreshTimer?.Stop(); _refreshTimer?.Dispose(); };
        }

        // ══════════════════════════════════════════════════════════════════
        //  BUILD UI  (no window buttons / Esc — the Dashboard owns the window,
        //  and this screen must not be dismissible while it is the gate)
        // ══════════════════════════════════════════════════════════════════
        private void BuildUI()
        {
            var header = new Panel { BackColor = PanelDark, Dock = DockStyle.Top, Height = 58 };
            header.Controls.Add(new Label
            {
                Text = "🔄  Shift Manager",
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Dock = DockStyle.Left,
                Width = 320,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 0, 0, 0)
            });
            _lblBadge = new Label
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(340, 20)
            };
            header.Controls.Add(_lblBadge);
            header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Border });
            Controls.Add(header);

            _body = new Panel { Dock = DockStyle.Fill, BackColor = BgDark, AutoScroll = true };
            Controls.Add(_body);
            _body.BringToFront();

            _pnlCenter = new Panel { BackColor = Color.Transparent, Width = W, Top = 28 };
            _body.Resize += (s, e) => CenterColumn();
            _body.Controls.Add(_pnlCenter);

            _pnlOpen = BuildOpenPanel();
            _pnlClose = BuildClosePanel();
            _pnlOpen.Location = Point.Empty;
            _pnlClose.Location = Point.Empty;
            _pnlCenter.Controls.Add(_pnlOpen);
            _pnlCenter.Controls.Add(_pnlClose);
            _pnlOpen.BringToFront();
        }

        private void CenterColumn()
        {
            if (_pnlCenter == null || _body == null) return;
            _pnlCenter.Left = Math.Max(0, (_body.ClientSize.Width - _pnlCenter.Width) / 2);
        }

        // ── OPEN: float + open in one step ────────────────────────────────
        private Panel BuildOpenPanel()
        {
            var pnl = new Panel { BackColor = Color.Transparent, Width = W };
            int y = 0;

            pnl.Controls.Add(MakeIcon("📂", new Point(0, y), 36));
            pnl.Controls.Add(MakeLbl("Open Shift", new Point(46, y + 6), TextWhite, 14F,
                W - 46, ContentAlignment.MiddleLeft, FontStyle.Bold));
            y += 54;

            var info = Card(0, y, W, 56);
            info.Controls.Add(new Label
            {
                Text = "No active shift. Enter the opening float and open your shift to start trading.",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Italic),
                ForeColor = AccOrange,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W - 28, 56),
                Location = new Point(14, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            pnl.Controls.Add(info);
            y += 68;

            pnl.Controls.Add(MakeLbl($"Cashier: User {_userId}" +
                (string.IsNullOrWhiteSpace(_companyName) ? "" : $"   |   {_companyName.Trim()}"),
                new Point(0, y), TextMuted, 9F, W, ContentAlignment.MiddleLeft));
            y += 30;

            pnl.Controls.Add(MakeLbl($"Opening float amount  ({_currencySymbol})",
                new Point(0, y), TextMuted, 8.5F));
            y += 24;

            _txtFloat = new TextBox
            {
                Font = new Font("Segoe UI", 22F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = InputBg,
                BorderStyle = BorderStyle.None,
                Text = ShiftState.PendingFloat > 0
                       ? ShiftState.PendingFloat.ToString("F2", CultureInfo.InvariantCulture) : "0",
                Size = new Size(W, 50),
                Location = new Point(0, y),
                TextAlign = HorizontalAlignment.Center
            };
            _txtFloat.Enter += (s, e) => { if (_txtFloat.Text == "0") _txtFloat.Text = ""; _txtFloat.SelectAll(); };
            _txtFloat.Leave += (s, e) => { if (string.IsNullOrWhiteSpace(_txtFloat.Text)) _txtFloat.Text = "0"; };
            _txtFloat.KeyPress += NumericOnly;
            _txtFloat.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; OpenShift(); }
            };
            pnl.Controls.Add(_txtFloat);
            y += 52;

            pnl.Controls.Add(Divider(0, y, W, AccBlue));
            y += 14;

            _btnOpenShift = MakeBtn("▶  Open Shift", AccGreen, new Point(0, y), new Size(W, 52));
            _btnOpenShift.Click += (s, e) => OpenShift();
            pnl.Controls.Add(_btnOpenShift);
            y += 64;

            pnl.Controls.Add(MakeLbl("Press Enter to open the shift",
                new Point(0, y), TextMuted, 8.5F, W, ContentAlignment.MiddleCenter, FontStyle.Italic));
            y += 28;

            pnl.Height = y;
            return pnl;
        }

        // ── CLOSE: summary + tender gate ──────────────────────────────────
        private Panel BuildClosePanel()
        {
            var pnl = new Panel { BackColor = Color.Transparent, Width = W };
            int y = 0;

            pnl.Controls.Add(MakeIcon("🔒", new Point(0, y), 36));
            pnl.Controls.Add(MakeLbl("  Shift", new Point(60, y + 8), TextWhite, 14F,
                W - 46, ContentAlignment.MiddleLeft, FontStyle.Bold));
            y += 54;

            var meta = Card(0, y, W, 96);
            _lblShiftOpened = RowLabel(meta, "Opened at", 10);
            _lblShiftUser = RowLabel(meta, "Opened by", 36);
            _lblFloatVal = RowLabel(meta, "Opening float", 62);
            pnl.Controls.Add(meta);
            y += 108;

            pnl.Controls.Add(SectionLabel("Session Summary", 0, y));
            y += 26;

            var sum = Card(0, y, W, 136);
            _lblTxCount = RowLabel(sum, "Transactions", 10);
            _lblCashRec = RowLabel(sum, "Cash received", 34);
            _lblCardRec = RowLabel(sum, "Card received", 58);
            _lblBankRec = RowLabel(sum, "Bank received", 82);
            _lblChangeGiven = RowLabel(sum, "Change given", 106);
            pnl.Controls.Add(sum);
            y += 148;

            var drawer = new Panel
            {
                BackColor = Color.FromArgb(40, 34, 197, 94),
                Size = new Size(W, 52),
                Location = new Point(0, y)
            };
            drawer.Region = RoundedRegion(drawer.Size, 8);
            drawer.Controls.Add(new Label
            {
                Text = "Expected in drawer",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(220, 52),
                Location = new Point(16, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            _lblExpectedDrawer = new Label
            {
                Text = "—",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(330, 52),
                Location = new Point(232, 0),
                TextAlign = ContentAlignment.MiddleRight
            };
            drawer.Controls.Add(_lblExpectedDrawer);
            pnl.Controls.Add(drawer);
            y += 64;

            _pnlTenderStatus = new Panel { Size = new Size(W, 48), Location = new Point(0, y) };
            _pnlTenderStatus.Region = RoundedRegion(_pnlTenderStatus.Size, 8);
            _lblTenderStatus = new Label
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W - 28, 48),
                Location = new Point(14, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _pnlTenderStatus.Controls.Add(_lblTenderStatus);
            pnl.Controls.Add(_pnlTenderStatus);
            y += 60;

            pnl.Controls.Add(Divider(0, y, W, AccRed));
            y += 14;

            _btnCloseShift = MakeBtn("■    Close Shift", AccRed, new Point(0, y), new Size(W, 52));
            _btnCloseShift.Click += (s, e) => CloseShift();
            pnl.Controls.Add(_btnCloseShift);
            y += 64;

            pnl.Controls.Add(MakeLbl("Complete the Tender Declaration first to enable closing",
                new Point(0, y), TextMuted, 8.5F, W, ContentAlignment.MiddleCenter, FontStyle.Italic));
            y += 28;

            pnl.Height = y;
            return pnl;
        }

        // ══════════════════════════════════════════════════════════════════
        //  STATE
        // ══════════════════════════════════════════════════════════════════
        private async Task RefreshStateAsync()
        {
            await ShiftState.RefreshShiftStatusAsync(_companyId, _userId);
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(ApplyState)); return; }
            ApplyState();
        }

        private void SetCloseEnabled(bool on)
        {
            _btnCloseShift.Tag = on ? null : "off";
            _btnCloseShift.BackColor = on ? AccRed : Color.FromArgb(55, 58, 68);
            _btnCloseShift.ForeColor = on ? Color.White : TextMuted;
            _btnCloseShift.Cursor = on ? Cursors.Hand : Cursors.No;
        }

        private void ApplyState()
        {
            if (IsDisposed) return;
            bool open = ShiftState.IsOpen;

            _lblBadge.Text = open ? $"● Shift Open  (User {ShiftState.OpenedByUserId})" : "● No shift open";
            _lblBadge.ForeColor = open ? TextGreen : AccRed;

            _pnlOpen.Visible = !open;
            _pnlClose.Visible = open;
            _pnlCenter.Height = open ? _pnlClose.Height : _pnlOpen.Height;

            if (!open) return;

            SetRow(_lblShiftOpened, ShiftState.OpenedAt.ToString("hh:mm tt  dd-MMM-yyyy"));
            SetRow(_lblShiftUser, ShiftState.OpenedByUserId.ToString());
            SetRow(_lblFloatVal, Money(ShiftState.OpeningFloat));
            SetRow(_lblTxCount, ShiftState.TxCount.ToString());
            SetRow(_lblCashRec, Money(ShiftState.CashReceived));
            SetRow(_lblCardRec, Money(ShiftState.CardReceived));
            SetRow(_lblBankRec, Money(ShiftState.BankReceived));
            SetRow(_lblChangeGiven, Money(ShiftState.ChangeGiven));
            _lblExpectedDrawer.Text = Money(Expected());

            // No "ShiftId > 0 ? ... : 1" fallback any more: with per-shift separation a
            // fake id would mix transactions from different shifts.
            var td = ShiftState.GetExistingTenderDeclaration(ShiftState.ShiftId);
            if (td.Exists)
            {
                _pnlTenderStatus.BackColor = Color.FromArgb(45, 34, 197, 94);
                _lblTenderStatus.Text = "✔  Tender declaration confirmed  —  Grand total: " +
                                        Money(td.CashCounted + td.CardAmount + td.BankAmount);
                _lblTenderStatus.ForeColor = TextGreen;
                SetCloseEnabled(true);
            }
            else
            {
                _pnlTenderStatus.BackColor = Color.FromArgb(50, 251, 146, 60);
                _lblTenderStatus.Text = "⚠  Tender declaration not confirmed. Complete it first.";
                _lblTenderStatus.ForeColor = AccOrange;
                SetCloseEnabled(false);
            }
        }

        private static decimal Expected() =>
            ShiftState.OpeningFloat + ShiftState.CashReceived + ShiftState.BankReceived
            + ShiftState.CardReceived - ShiftState.ChangeGiven;

        private string Money(decimal v) => $"{_currencySymbol} {v.ToString("F2", CultureInfo.InvariantCulture)}";

        // ══════════════════════════════════════════════════════════════════
        //  OPEN SHIFT  (save float + open, one action)
        // ══════════════════════════════════════════════════════════════════
        private async void OpenShift()
        {
            if (_busy) return;

            if (ShiftState.IsOpen)
            {
                MessageBox.Show("A shift is already open. Close it first.",
                    "Shift Active", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(_txtFloat.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt)
                || amt <= 0)
            {
                MessageBox.Show("Please enter a valid opening float greater than zero.",
                    "Invalid Amount", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtFloat.Focus();
                return;
            }

            _busy = true;
            _btnOpenShift.Enabled = false;
            try
            {
                ShiftState.SetPendingFloat(amt);
                bool opened = await ShiftState.OpenShift(_userId, _companyId, amt);

                if (!opened)
                {
                    MessageBox.Show("Could not open shift. A shift may already be active.",
                        "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                await RefreshStateAsync();
                ShiftStateChanged?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) _btnOpenShift.Enabled = true;
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  CLOSE SHIFT
        // ══════════════════════════════════════════════════════════════════
        private void CloseShift()
        {
            if (!ShiftState.IsOpen)
            {
                MessageBox.Show("No active shift to close.", "No Shift",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var td = ShiftState.GetExistingTenderDeclaration(ShiftState.ShiftId);
            if (!td.Exists)
            {
                MessageBox.Show(
                    "Tender declaration has not been confirmed for this shift.\n\n" +
                    "Please complete the Tender Declaration before closing.",
                    "Tender Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal expected = Expected();
            decimal declared = td.CashCounted + td.CardAmount + td.BankAmount;

            var confirm = MessageBox.Show(
                $"Close this shift?\n\n" +
                $"Opened at    : {ShiftState.OpenedAt:hh:mm tt  dd-MMM-yyyy}\n" +
                $"Transactions : {ShiftState.TxCount}\n" +
                $"Expected     : {Money(expected)}\n" +
                $"Declared     : {Money(declared)}\n" +
                $"Variance     : {Money(declared - expected)}",
                "Confirm Close Shift", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            bool closed = ShiftState.CloseShift(_userId, td.CashCounted, 0m, td.CardAmount, td.BankAmount);
            if (!closed)
            {
                MessageBox.Show("Failed to close the shift. Please check the tender declaration.",
                    "Close Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            MessageBox.Show("Shift closed successfully.", "Done",
                MessageBoxButtons.OK, MessageBoxIcon.Information);

            ApplyState();                                   // flips back to the Open panel
            ShiftStateChanged?.Invoke(this, EventArgs.Empty); // host re-locks navigation
        }

        // ══════════════════════════════════════════════════════════════════
        //  UI HELPERS
        // ══════════════════════════════════════════════════════════════════
        private static void NumericOnly(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != '.') e.Handled = true;
            if (e.KeyChar == '.' && ((TextBox)sender).Text.Contains('.')) e.Handled = true;
        }

        private Panel Card(int x, int y, int w, int h)
        {
            var p = new Panel { BackColor = CardDark, Size = new Size(w, h), Location = new Point(x, y) };
            p.Region = RoundedRegion(p.Size, 10);
            return p;
        }

        private Label RowLabel(Panel parent, string caption, int y)
        {
            parent.Controls.Add(new Label
            {
                Text = caption,
                Font = new Font("Segoe UI", 9F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(200, 22),
                Location = new Point(16, y),
                TextAlign = ContentAlignment.MiddleLeft
            });
            var val = new Label
            {
                Text = "—",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(340, 22),
                Location = new Point(216, y),
                TextAlign = ContentAlignment.MiddleRight
            };
            parent.Controls.Add(val);
            return val;
        }

        private Control SectionLabel(string text, int x, int y)
        {
            var p = new Panel { Size = new Size(W, 20), Location = new Point(x, y), BackColor = Color.Transparent };
            p.Paint += (s, e) =>
            {
                using var f = new Font("Segoe UI", 8F);
                var sz = TextRenderer.MeasureText(text, f);
                TextRenderer.DrawText(e.Graphics, text, f, new Point(0, 2), TextMuted);
                using var pen = new Pen(Border);
                e.Graphics.DrawLine(pen, sz.Width + 6, 10, p.Width, 10);
            };
            return p;
        }

        private Panel Divider(int x, int y, int w, Color color) =>
            new Panel { BackColor = color, Size = new Size(w, 2), Location = new Point(x, y) };

        private Label MakeIcon(string emoji, Point loc, int size) => new Label
        {
            Text = emoji,
            Font = new Font("Segoe UI Emoji", size * 0.55F),
            ForeColor = TextWhite,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = loc
        };

        private void SetRow(Label lbl, string text)
        {
            if (lbl == null) return;
            lbl.Text = text;
            lbl.ForeColor = TextWhite;
        }

        private Label MakeLbl(string text, Point loc, Color color, float sz, int width = 0,
            ContentAlignment align = ContentAlignment.TopLeft, FontStyle style = FontStyle.Regular)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", sz, style),
                ForeColor = color,
                BackColor = Color.Transparent,
                AutoSize = width == 0,
                Size = width > 0 ? new Size(width, Math.Max(24, (int)Math.Ceiling(sz * 2.1f))) : Size.Empty,
                Location = loc,
                TextAlign = align
            };
        }

        private Button MakeBtn(string text, Color bg, Point loc, Size size)
        {
            var b = new Button
            {
                Text = text,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = bg,
                FlatStyle = FlatStyle.Flat,
                Size = size,
                Location = loc,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            b.Region = RoundedRegion(size, 8);
            b.MouseEnter += (s, e) => { if ((b.Tag as string) != "off" && b.Enabled) b.BackColor = ControlPaint.Dark(bg, 0.12f); };
            b.MouseLeave += (s, e) => { if ((b.Tag as string) != "off" && b.Enabled) b.BackColor = bg; };
            return b;
        }

        private static Region RoundedRegion(Size s, int r)
        {
            var path = new GraphicsPath();
            int d = r * 2;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(s.Width - d, 0, d, d, 270, 90);
            path.AddArc(s.Width - d, s.Height - d, d, d, 0, 90);
            path.AddArc(0, s.Height - d, d, d, 90, 90);
            path.CloseFigure();
            return new Region(path);
        }

        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); e.Graphics.Clear(BgDark); }
    }
}