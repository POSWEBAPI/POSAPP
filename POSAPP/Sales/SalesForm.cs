
using iText.Layout.Properties;
using Microsoft.Data.Sqlite;
using POSAPP.Invoice;
using POSAPP.Payment;
using POSAPP.Reports;
using POSAPP.Shift;
using QRCoder;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.DirectoryServices.ActiveDirectory;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static iText.StyledXmlParser.Jsoup.Select.Evaluator;
using static POSAPP.login;
using static POSAPP.Reports.InvoiceData;
using static System.Net.WebRequestMethods;
namespace POSAPP
{
    public partial class SalesForm : Form
    {
        // ── Palette ────────────────────────────────────────────────────────────
        // ── Palette (navy-slate dark, matches the navy sidebar) ────────────────
        private static readonly Color BgDark = Color.FromArgb(15, 23, 42);   // page
        private static readonly Color PanelDark = Color.FromArgb(24, 34, 56);   // cards
        private static readonly Color PanelDark2 = Color.FromArgb(30, 42, 66);   // alt row / tiles
        private static readonly Color PanelDark3 = Color.FromArgb(27, 38, 61);   // alt row
        private static readonly Color AccGreen = Color.FromArgb(34, 197, 94);
        private static readonly Color AccBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccOrange = Color.FromArgb(251, 146, 60);
        private static readonly Color AccPurple = Color.FromArgb(167, 92, 237);
        private static readonly Color AccRed = Color.FromArgb(239, 68, 68);
        private static readonly Color AccCyan = Color.FromArgb(20, 184, 166);
        private static readonly Color AccYellow = Color.FromArgb(234, 179, 8);
        private static readonly Color TextWhite = Color.FromArgb(241, 245, 249);
        private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
        private static readonly Color TextGreen = Color.FromArgb(52, 211, 153);
        private static readonly Color Border = Color.FromArgb(45, 60, 90);
        private static readonly Color InputBg = Color.FromArgb(15, 23, 42);

        // ── State ──────────────────────────────────────────────────────────────
        private decimal _subtotal = 0m;
        private decimal _taxRate = 0.14m;
        private bool _drag;
        private Point _dragCursor, _dragForm;
        private decimal _splitCash = 0m;
        private decimal _splitUpi = 0m;
        private decimal _splitCard = 0m;
        private string _activeSplit = "cash";
        private string _numpadBuffer = "";
        private bool _isCreditSale = false;
        private Panel _pnlSaleTypeToggle;
        private Panel _btnNormalSaleToggle;
        private Panel _btnCreditSaleToggle;
        private Label _lblNormalSaleToggle;
        private Label _lblCreditSaleToggle;
        private string _barcodeBuffer = "";
        private static DateTime _lastProductApiRefreshUtc = DateTime.MinValue;
        private System.Windows.Forms.Timer _barcodeTimer;
        private bool _isSelecting = false;
        private bool _isTendering = false;
        private bool? _onlineCache = null;
        private System.Windows.Forms.Timer _connectivityTimer;
        private bool _connectivityCheckInProgress;
        private bool _wasOnline;
        private bool _reconnectInProgress;
        private DateTime _onlineChecked = DateTime.MinValue;
        private const int ONLINE_CACHE_SECONDS = 30;
        private string _selectedUpiMethodName = "UPI / QR";
        private string _customerNameValue = "";
        private List<CustomerFullDto> _customersList = new();
        private CustomerFullDto _selectedCustomer;
        private ComboBox _cmbCustomer;
        private const string DEFAULT_CUSTOMER_NAME = "Walk-in";
        private string _customerAddressValue = "";
        private decimal _customerDiscountPct = 0m;
        private string _salesOfficeInfo = "";
        private string _customerVatValue = "";
        private decimal _roundingIncrement = 0.05m;
        private List<UomDto> _uomMaster = new();
        private List<TaxDto> _taxMaster = new();
        private TaxDto _selectedTax = null;      // order-level tax, replaces fixed _taxRate
        private ComboBox _cmbTax;
        private System.Windows.Forms.Timer _stockSyncTimer;
        private bool _stockSyncInProgress = false;
        private const int STOCK_SYNC_INTERVAL_MS = 5 * 60 * 1000; // 5 minutes// order-level dropdown, sits near nudDiscount
        public bool IsQuotation { get; set; } = false;
        private bool IsEmbedded => !this.TopLevel;

        private System.Windows.Forms.Timer _productSyncTimer;
        private System.Windows.Forms.Timer _offlineOrderSyncTimer;
        private bool _productSyncInProgress = false;
        private bool _offlineSyncInProgress = false;


        private bool _lastOrderQueuedOffline = false;

        private const int PRODUCT_SYNC_INTERVAL_MS = 5 * 60 * 1000;      // 5 minutes
        private const int OFFLINE_ORDER_SYNC_INTERVAL_MS = 60 * 1000;   // was 5 min

        // Add this anywhere near the top of SalesForm class, with the other properties
        // public int CompanyId => _companyId;

        private const int DEFAULT_STORE_ID = 1;   // ← change to your real StoreID if needed
        private int _storeId = DEFAULT_STORE_ID;
        private Dictionary<string, int> _salesFrequency = new(StringComparer.OrdinalIgnoreCase);
        // Add this field at the top of SalesForm class with other state fields:
        private bool _wasCompletedFromPendingInvoice = false;
        private System.Windows.Forms.Timer _searchDebounce;
        // ── Hot items tooltip ──────────────────────────────────────────────────────
        private ToolTip _hotItemsTooltip;
        public event EventHandler ExitRequested;
        // ── Customer ───────────────────────────────────────────────────────────────
        // private string _customerAddressValue = "";
        private Panel _customerAddressWrapper;
        private TextBox txtCustomerAddress; // add this field


        // ── Product source toggle ──────────────────────────────────────────────
        // true  = load from D365 API  |  false = load from local API / SQLite
        internal bool _useD365;
        private bool _isD365Mode = false;
        private System.Windows.Forms.Timer _resizeDebounce;
        // ── Pending invoice mode ───────────────────────────────────────────────
        // When true: payment restricted to Cash / Card / Bank Transfer only
        internal bool _isPendingInvoiceMode = false;
        // When true, GrandTotal()/UpdateTotals() skip applying _taxRate — used for
        // Sales-Order-sourced pending invoices whose total already includes tax.
        private bool _taxAlreadyIncluded = false;
        private string _currentPendingSourceKey = null; // immune to lblInvoiceNo.Text being overwritten elsewhere

        // ── Float cash ────────────────────────────────────────────────────────
        private Label lblFloatDisplay;
        private Label lblChargesInfo;
        private int _totalsParentBaseH = -1;
        private ToolTip _stockTip = new ToolTip();

        // ── Company settings ───────────────────────────────────────────────────
        internal string _currencySymbol = "P";
        private int _currencyId = 1;
        private decimal _defaultDiscountPct = 0m;
        private string _companyName = "";
        private string _companyVat = "";
        private string _companyWebsite;
        private List<ChargeDto> _chargesMaster = new();
        private List<SaleCharge> _charges = new();
        private bool _chargesAllocated = false;
        private Button btnCharges;

        // ── Merchant credentials ───────────────────────────────────────────────
        private string _snapScanCode = "";
        private string _yocoSlug = "";
        private string _zapperQrUrl = "";
        private string _mtnMoMoCode = "";
        private string _fnbEWalletNo = "";
        private string _orangeCode = "";
        private string _capitecMerch = "";
        private string _vodaPayCode = "";
        private string _eftBankName = "";
        private string _eftAccountNo = "";
        private string _companyAddress = "Company Address";
        private string _companyPhone = "Phonenumber";
        private Button btnPrintLast;
        private List<SalesOrderApi.BankAccountDto> _bankAccounts = new();
        private SalesOrderApi.BankAccountDto _selectedBankAccount = null;
        private List<PaymentTermDto> _paymentTerms = new();
        private PaymentTermDto _selectedPaymentTerm = null;
        private DateTime _deliveryDate = DateTime.Today;
        private Panel _pnlOrderInfo;
        private Label _lblPaymentTermValue, _lblDeliveryValue;
        private ContextMenuStrip _termMenu;

        // ── Last sale reprint tracking ─────────────────────────────────────
        private ReceiptData _lastReceiptData = null;
        private bool _lastSaleWasPrinted = false;

        // ── Payment methods ────────────────────────────────────────────────────
        private List<PaymentMethodDto> _digitalPaymentMethods = new List<PaymentMethodDto>();

        // ── Customer names ─────────────────────────────────────────────────────
        private List<string> _customerNames = new List<string>();

        // ── Cart ───────────────────────────────────────────────────────────────
        private class CartItem
        {
            public string Name { get; set; }
            public int ItemId { get; set; }
            public decimal OriginalPrice { get; set; }
            public decimal Price { get; set; }
            public decimal Qty { get; set; }
            public decimal DiscountPct { get; set; }
            public string Barcode { get; set; }
            public int UOM { get; set; } = 1;
            public string UOMName { get; set; } = "";
            public List<UomDto> AvailableUOMs { get; set; } = new();

            // ── NEW: per-line tax ─────────────────────────────
            public int TaxId { get; set; } = 0;
            public string TaxCode { get; set; } = "";
            public decimal TaxPercentage { get; set; } = 0m;

            public decimal Total => Math.Round(Price * Qty * (1m - DiscountPct / 100m), 2);
            public decimal DiscountAmt => Math.Round(Price * Qty * (DiscountPct / 100m), 2);

            // Tax computed on the discounted (taxable) amount — mirrors calculateLine() in React
            public decimal TaxAmt => Math.Round(Total * (TaxPercentage / 100m), 2);
            public decimal TotalWithTax => Total + TaxAmt;
            public decimal NetWithCharges => Total + Charges;
            public decimal Charges { get; set; } = 0m;
             
        }
        private List<CartItem> _cart = new List<CartItem>();

        private class Product
        {
            public string Name { get; set; }
            public int ItemId { get; set; }
            public decimal Price { get; set; }
            public string Barcode { get; set; }
            public string Category { get; set; }
            public int UOM { get; set; } = 1;
            public List<UomDto> AvailableUOMs { get; set; } = new();
            public int SalesTaxID { get; set; }
        }
    
        private class D365ProductDetail
        {
            public string DataAreaId { get; set; } = "";
            public string ItemId { get; set; } = "";
            public string NameAlias { get; set; } = "";
            public string OnHandModifiedDateTime { get; set; } = "";
            public decimal AvailPhysical { get; set; }
            public string InventLocationId { get; set; } = "";
            public decimal Amount { get; set; }
            public string InventSiteId { get; set; } = "";
            public string WMSLocationId { get; set; } = "";
            public string AccountRelation { get; set; } = "";
            public string ODataEtag { get; set; } = "";
        }
        private Dictionary<string, List<D365ProductDetail>> _d365Details =
        new Dictionary<string, List<D365ProductDetail>>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, Product> _barcodeMap =
            new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        // ── Stock cache (from API, not local SQLite) ──────────────────────────
        private Dictionary<string, (decimal onHand, decimal reserved)> _stockCache =
            new Dictionary<string, (decimal, decimal)>(StringComparer.OrdinalIgnoreCase);
        private bool _stockCacheLoaded = false;
        private List<Product> _catalog = new List<Product>();
        internal readonly int _companyId;

        // ── Wrappers / dropdown ────────────────────────────────────────────────
        private ListBox _customerDropdown;
        private Panel _customerWrapper;
        private Panel _searchWrapper;
        private Panel _barcodeWrapper;
        private DayEndScheduler _scheduler;
        private Label lblNumpadDisplay;
        // ── Busy overlay ─────────────────────────────────────────────────────────
        private Panel _busyOverlay;
        private Label _busyLabel;
        private System.Windows.Forms.Timer _busyTimer;
        private int _busyAngle, _busyCount;

        private sealed class BusyScope : IDisposable
        {
            private SalesForm _owner;
            public BusyScope(SalesForm owner) { _owner = owner; }
            public void Dispose()
            {
                var o = _owner; _owner = null;      // safe to dispose twice
                o?.HideBusy();
            }
        }

        private void BuildBusyOverlay()
        {
            _busyOverlay = new Panel { Visible = false, Dock = DockStyle.Fill, Cursor = Cursors.WaitCursor };
            typeof(Panel).GetProperty("DoubleBuffered",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.SetValue(_busyOverlay, true);

            _busyLabel = new Label();

            _busyOverlay.Paint += (s, pe) =>
            {
                var g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(15, 23, 42));        // solid dim background

                int w = 260, h = 150;
                var card = new Rectangle((_busyOverlay.Width - w) / 2, (_busyOverlay.Height - h) / 2, w, h);
                using (var path = RoundedPath(card, 14))
                using (var fill = new SolidBrush(Color.FromArgb(30, 38, 58)))
                using (var pen = new Pen(Color.FromArgb(60, 78, 112), 1.5f))
                { g.FillPath(fill, path); g.DrawPath(pen, path); }

                // spinner: 12 fading dots
                int cx = card.X + w / 2, cy = card.Y + 52, r = 20;
                for (int i = 0; i < 12; i++)
                {
                    double a = (i * 30 + _busyAngle) * Math.PI / 180.0;
                    int alpha = 40 + (int)(215 * ((12 - i) / 12.0));
                    using var b = new SolidBrush(Color.FromArgb(alpha, AccGreen));
                    g.FillEllipse(b, (float)(cx + Math.Cos(a) * r) - 3.5f, (float)(cy + Math.Sin(a) * r) - 3.5f, 7, 7);
                }

                using var f = new Font("Segoe UI", 10F, FontStyle.Bold);
                TextRenderer.DrawText(g, _busyLabel.Text, f,
                    new Rectangle(card.X, card.Y + 92, w, 36), TextWhite,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };

            _busyTimer = new System.Windows.Forms.Timer { Interval = 40 };
            _busyTimer.Tick += (s, e) => { _busyAngle = (_busyAngle + 30) % 360; _busyOverlay.Invalidate(); };

            this.Controls.Add(_busyOverlay);
        }

        private IDisposable ShowBusy(string message = "Processing…")
        {
            if (this.InvokeRequired)
                return (IDisposable)this.Invoke(new Func<IDisposable>(() => ShowBusy(message)));

            if (_busyOverlay == null) BuildBusyOverlay();
            _busyCount++;
            _busyLabel.Text = message;
            _busyOverlay.Visible = true;
            _busyOverlay.BringToFront();
            _busyTimer.Start();
            _busyOverlay.Update();            // paint immediately, before the slow work starts
            return new BusyScope(this);
        }

        private void HideBusy()
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired) { this.BeginInvoke(new Action(HideBusy)); return; }
            if (_busyCount > 0) _busyCount--;
            if (_busyCount == 0 && _busyOverlay != null)
            {
                _busyTimer.Stop();
                _busyOverlay.Visible = false;
            }
        }

        // ── DB path ───────────────────────────────────────────────────────────
        private static readonly string _dbPath =
            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ShriPOS.db");

        // ── API URL ───────────────────────────────────────────────────────────
        private static string ApiBaseUrl => AppConfig.BaseUrl.TrimEnd('/');

        // Toast window that never steals focus from the search box
        internal class ToastForm : Form
        {
            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                    return cp;
                }
            }
        }

        // ── Constructor ───────────────────────────────────────────────────────
        public SalesForm(int companyId)
        {
            _companyId = companyId;
            InitializeComponent();
            this.SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.DoubleBuffer, true);
            this.UpdateStyles();
            _barcodeTimer = new System.Windows.Forms.Timer { Interval = 120 };
            //_barcodeTimer.Tick += BarcodeTimer_Tick;
        }
        public SalesForm() : this(0) { }

        // ══════════════════════════════════════════════════════════════════════
        //  LOAD
        // ══════════════════════════════════════════════════════════════════════
        private async void SalesForm_Load(object sender, EventArgs e)
        {
            SalesOrderApi.BaseUrl = ApiBaseUrl;
            lblOperator.Text = "ADMIN";
            POSAPP.Printer.StockSettings.Load();
            if (string.IsNullOrWhiteSpace(lblInvoiceNo.Text) || lblInvoiceNo.Text.StartsWith("INV-"))
                lblInvoiceNo.Text = "";

            // ── clock ────────────────────────────────────────────────────────────
            lblTime.Text = DateTime.Now.ToString("HH:mm");
            lblDate.Text = DateTime.Now.ToString("ddd, dd MMM");
            var clock = new System.Windows.Forms.Timer { Interval = 30000 };
            clock.Tick += (s, ev) =>
            {
                lblTime.Text = DateTime.Now.ToString("HH:mm");
                lblDate.Text = DateTime.Now.ToString("ddd, dd MMM");
            };
            clock.Start();

            // ── hot-items resize debounce ────────────────────────────────────────
            int lastHotItemsWidth = panelHotItems.ClientSize.Width;
            var hotItemsResizeDebounce = new System.Windows.Forms.Timer { Interval = 150 };
            hotItemsResizeDebounce.Tick += (s, ev) =>
            {
                hotItemsResizeDebounce.Stop();
                if (panelHotItems.ClientSize.Width != lastHotItemsWidth)
                {
                    lastHotItemsWidth = panelHotItems.ClientSize.Width;
                    RequestHotItemsRebuild();
                }
            };
            panelHotItems.Resize += (s, ev) => { hotItemsResizeDebounce.Stop(); hotItemsResizeDebounce.Start(); };

            // ── inputs ───────────────────────────────────────────────────────────
            txtSearch.TextChanged += TxtSearch_TextChanged;
            txtSearch.KeyDown += TxtSearch_KeyDown;
            txtCustomer.TextChanged += TxtCustomer_TextChanged;
            txtCustomer.KeyDown += TxtCustomer_KeyDown;
            ApplyModernStyle(txtSearch, "Search products…", AccBlue, out _searchWrapper);
            ApplyModernStyle(txtCustomer, "Search customer…", AccPurple, out _customerWrapper);

            // Maximise ONCE, before the rest of the layout work (was done at the very end)
            this.KeyPreview = true;
            if (this.WindowState != FormWindowState.Maximized) btnMax_Click(sender, e);

            // ── build the whole UI shell (cheap, synchronous, no I/O) ────────────
            this.SuspendLayout();
            BuildAutocomplete();
            SetD365Mode(true);
            BuildCustomerSelectDropdown();
            this.Controls.Add(listSearchResults);
            listSearchResults.BringToFront();
            BuildCustomerDropdown();
            SetActiveSplit("cash");
            LoadCompanyInfo();

            nudDiscount.Value = _defaultDiscountPct;
            BuildGrandTotalBigLabel();
            BuildStockReductionLabel();
            BuildPaymentTermAndDeliveryControls();

            panelCentre.SizeChanged += (s, ev) => RepositionTitleButtons();
            panelLeft.Resize += (s, ev) =>
            {
                int fixedH = panelSearchCard.Height + panelDiscountCard.Height + 12;
                int availH = panelLeft.ClientSize.Height - fixedH;
                if (availH < 200) return;
                panelHotCard.Height = Math.Max(180, (int)(availH * 0.55));
            };
            this.Resize += (s, ev) =>
            {
                _resizeDebounce?.Stop();
                _resizeDebounce?.Dispose();
                _resizeDebounce = new System.Windows.Forms.Timer { Interval = 150 };
                _resizeDebounce.Tick += (ts, te) =>
                {
                    _resizeDebounce.Stop();
                    _resizeDebounce.Dispose();
                    _resizeDebounce = null;
                    if (this.IsDisposed || !this.IsHandleCreated) return;
                    RepositionTitleButtons();
                    RepositionDropdown();
                    RepositionSearchResults();
                };
                _resizeDebounce.Start();
            };

            btnPrintLast = new Button
            {
                Text = "🖨  Reprint",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.FromArgb(38, 52, 80),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(104, 28),
                Cursor = Cursors.Hand,
                Name = "btnPrintLast"
            };
            btnPrintLast.FlatAppearance.BorderSize = 0;
            btnPrintLast.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 76, 96);
            btnPrintLast.Click += (s, ev) => ShowReprintHistory();

            BuildFloatFooterLabel();                 // shows "No shift open" until the shift loads below
            panelFooterBar.Controls.Add(btnPrintLast);
            panelFooterBar.SizeChanged += (s, ev) => PositionFooterButtons();
            PositionFooterButtons();
            BuildNumpadDisplay();
            BuildChargesButton();

            RefreshCart();
            UpdateTotals();
            RepositionTitleButtons();
            this.ResumeLayout(true);

            if (!System.IO.File.Exists(_dbPath))
            {
                ShowStatus($"Database not found: {_dbPath}", false);
                ShowAlert("Database Missing",
                    $"Database file not found!\n\nExpected:\n{_dbPath}\n\nCopy ShriPOS.db next to POSAPP.exe and restart.",
                    AlertKind.Error);
                return;
            }

            FocusSearchBox();                         // the user can type now
            await InitDataAsync();                    // everything below is off the UI path
        }

        private async Task InitDataAsync()
        {
            try
            {
                ShowStatus("Loading products…", true);

                // 1. DB prep — once, on a worker thread, BEFORE the parallel loaders start
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    try { SalesRepository.EnsureSchema(); } catch (Exception ex) { ShowStatus("DB schema error: " + ex.Message, false); }
                    try { SalesRepository.EnsurePendingInvoiceSchema(); } catch (Exception ex) { ShowStatus("Pending schema error: " + ex.Message, false); }
                    try { SalesRepository.EnsureRecentSalesSchema(); } catch (Exception ex) { ShowStatus("Recent sales error: " + ex.Message, false); }
                    try { ShiftSchema.Ensure(_dbPath); } catch (Exception ex) { ShowStatus("Shift schema error: " + ex.Message, false); }
                    try { ShiftState.LoadFromDb(_companyId, CurrentUser.UserInfo.UserID); } catch (Exception ex) { ShowStatus("Shift load error: " + ex.Message, false); }
                }).ConfigureAwait(true);

                RefreshFloatLabel();
                PositionFooterButtons();

                // 2. Local data in parallel → UI becomes useful immediately (no network)
                await Task.WhenAll(
                    Task.Run(LoadSalesFrequency),
                    LoadProductsFromLocalCacheAsync(),
                    LoadStockCacheFromLocalAsync(),
                    LoadTodayRecentSalesAsync()).ConfigureAwait(true);

                RequestHotItemsRebuild();
                StartProductSyncTimer();
                StartOfflineOrderSyncTimer();
                StartStockSyncTimer();
                StartConnectivityMonitor();

                // 3. Network refreshes — fire and forget, never block the UI
                _ = LoadNetworkDataAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("InitDataAsync: " + ex);
                ShowStatus("Startup error: " + ex.Message, false);
            }
        }
        private void StartConnectivityMonitor()
        {
            if (_connectivityTimer != null) return;
            _wasOnline = _onlineCache ?? false;

            _connectivityTimer = new System.Windows.Forms.Timer { Interval = 8000 };
            _connectivityTimer.Tick += async (s, e) => await CheckConnectivityAsync().ConfigureAwait(true);
            _connectivityTimer.Start();
        }

        private async Task CheckConnectivityAsync()
        {
            if (_connectivityCheckInProgress || this.IsDisposed) return;
            _connectivityCheckInProgress = true;
            try
            {
                bool now = await IsOnlineAsync().ConfigureAwait(true);

                // refresh the shared cache so GetOnline()/GetOnlineAsync() reflect reality immediately
                _onlineCache = now;
                _onlineChecked = DateTime.UtcNow;

                if (now && !_wasOnline)
                {
                    _wasOnline = true;
                    await OnConnectionRestoredAsync().ConfigureAwait(true);
                }
                else if (!now && _wasOnline)
                {
                    _wasOnline = false;
                    ShowStatus("📴 Connection lost — working offline with local data.", false);
                }
            }
            catch (Exception ex) { Debug.WriteLine("CheckConnectivityAsync: " + ex.Message); }
            finally { _connectivityCheckInProgress = false; }
        }

        private async Task OnConnectionRestoredAsync()
        {
            if (_reconnectInProgress) return;
            _reconnectInProgress = true;
            try
            {
                ShowStatus("🌐 Back online — syncing data…", true);

                // force the product refresh (otherwise skipped by the 5-minute throttle)
                _lastProductApiRefreshUtc = DateTime.MinValue;

                await LoadNetworkDataAsync().ConfigureAwait(true);   // products, customers, tax, UOM, stock…
                _ = SyncAllOfflineDataAsync();                       // push queued sales/payments/stock now

                ShowStatus("✓ Online — data synced.", true);
            }
            catch (Exception ex) { Debug.WriteLine("OnConnectionRestoredAsync: " + ex.Message); }
            finally { _reconnectInProgress = false; }
        }
        private async Task LoadNetworkDataAsync()
        {
            try
            {
                bool online = await GetOnlineAsync().ConfigureAwait(true);   // warms the cache, no UI freeze
                var tasks = new List<Task> { LoadCustomersAsync() };          // has its own local fallback

                if (online)
                {
                    // Product refresh needs the UOM master (pack sizes), so chain them
                    tasks.Add(Task.Run(async () =>
                    {
                        await LoadUomMasterAsync().ConfigureAwait(false);
                        if ((DateTime.UtcNow - _lastProductApiRefreshUtc).TotalMilliseconds > PRODUCT_SYNC_INTERVAL_MS)
                            await RefreshProductsFromApiAsync().ConfigureAwait(false);
                    }));
                    tasks.Add(LoadTaxMasterAsync());
                    tasks.Add(LoadPaymentTermsAsync());
                    tasks.Add(LoadChargesMasterAsync());
                    tasks.Add(LoadBankAccountsAsync());
                    tasks.Add(LoadCurrencyContextAsync());
                    tasks.Add(LoadStockCacheAsync());
                }
                else
                {
                    // Offline: go straight to the local snapshot instead of waiting for HTTP timeouts
                    tasks.Add(Task.Run(async () =>
                    {
                        await LoadTaxMasterFromLocalAsync().ConfigureAwait(false);
                        this.BeginInvoke(new Action(BuildTaxDropdown));
                    }));
                    ShowStatus("📴 Offline — using local data.", true);
                }

                await Task.WhenAll(tasks).ConfigureAwait(true);
            }
            catch (Exception ex) { Debug.WriteLine("LoadNetworkDataAsync: " + ex.Message); }
        }

        private async Task LoadTodayRecentSalesAsync()
        {
            try
            {
                var rows = await Task.Run(() => GetShiftRecentSales()).ConfigureAwait(true);
                panelRecentSales.SuspendLayout();
                foreach (var (inv, total, date) in rows.AsEnumerable().Reverse())
                    AppendRecentSaleRow(inv, total, date);
                panelRecentSales.ResumeLayout();
            }
            catch (Exception ex) { Debug.WriteLine("LoadTodayRecentSalesAsync: " + ex.Message); }
        }
        // ══════════════════════════════════════════════════════════════════════
        //  STYLED ALERTS  (modal popup + non-blocking toast)
        // ══════════════════════════════════════════════════════════════════════
        private enum AlertKind { Error, Warning, Info, Success }

        private void StartOfflineOrderSyncTimer()
        {
            if (_offlineOrderSyncTimer != null) return;
            _offlineOrderSyncTimer = new System.Windows.Forms.Timer { Interval = OFFLINE_ORDER_SYNC_INTERVAL_MS };
            _offlineOrderSyncTimer.Tick += async (s, e) => await SyncAllOfflineDataAsync().ConfigureAwait(true);
            _offlineOrderSyncTimer.Start();
            _ = SyncAllOfflineDataAsync();      // pick up anything queued in a previous session
        }
        private async Task LoadPaymentTermsAsync()
        {
            try
            {
                using var http = CreateAuthedClient(TimeSpan.FromSeconds(15));
                // ⚠ adjust the route to whatever getPaymentTerms() hits in paymentTermApi.js
                var resp = await http.GetAsync($"{ApiBaseUrl}/api/PaymentTerm/getall").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return;

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);
                JsonElement arr = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? d : root;
                if (arr.ValueKind != JsonValueKind.Array) return;

                var list = new List<PaymentTermDto>();
                foreach (var row in arr.EnumerateArray())
                {
                    int id = (int)GetDecProp(row, "paymentTermID", "paymentTermId", "id");
                    string name = GetStrProp(row, "description", "paymentTermName", "termName", "name");
                    if (id > 0 && !string.IsNullOrWhiteSpace(name))
                        list.Add(new PaymentTermDto { PaymentTermID = id, Description = name });
                }

                _paymentTerms = list; 
            }
            catch (Exception ex) { Debug.WriteLine("LoadPaymentTermsAsync: " + ex.Message); }
        }





        private void ShowAlert(string title, string message, AlertKind kind = AlertKind.Warning, IWin32Window owner = null)
        {
            if (this.InvokeRequired) { this.Invoke(new Action(() => ShowAlert(title, message, kind, owner))); return; }

            Color accent, accentBg;
            switch (kind)
            {
                case AlertKind.Error: accent = AccRed; accentBg = Color.FromArgb(60, 24, 28); break;
                case AlertKind.Success: accent = AccGreen; accentBg = Color.FromArgb(18, 55, 35); break;
                case AlertKind.Info: accent = AccBlue; accentBg = Color.FromArgb(22, 38, 70); break;
                default: accent = AccOrange; accentBg = Color.FromArgb(60, 45, 18); break;
            }

            float scale = this.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * scale);

            int W = S(460), M = S(28);

            using var titleFont = new Font("Segoe UI", 13F, FontStyle.Bold);
            using var msgFont = new Font("Segoe UI", 10F);
            using var btnFont = new Font("Segoe UI", 10.5F, FontStyle.Bold);

            int titleH = titleFont.Height + S(8);
            int msgH = TextRenderer.MeasureText(message, msgFont, new Size(W - M * 2, 0),
                           TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + S(8);
            msgH = Math.Min(msgH, S(320));
            int btnH = Math.Max(S(42), btnFont.Height + S(18));

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,      // we centre it ourselves below
                BackColor = Color.FromArgb(22, 26, 36),
                ShowInTaskbar = false,
                KeyPreview = true,
                AutoScaleMode = AutoScaleMode.None             // we do our own DPI scaling
            };

            // accent bar
            dlg.Controls.Add(new Panel { Size = new Size(W, S(5)), Location = Point.Empty, BackColor = accent });

            int y = S(28);

            // ── icon: drawn by hand, no emoji glyph to clip ───────────────────────────
            int icoSize = S(56);
            var ico = new Panel
            {
                Size = new Size(icoSize, icoSize),
                Location = new Point((W - icoSize) / 2, y),
                BackColor = accentBg
            };
            ico.Region = MakeRoundedRegion(ico.Size, icoSize / 2);
            ico.Paint += (s, pe) =>
            {
                var g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float cx = icoSize / 2f, cy = icoSize / 2f, u = icoSize / 56f;

                if (kind == AlertKind.Success)
                {
                    using var pen = new Pen(accent, 4.5f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(pen, new[]
                    {
                new PointF(cx - 12 * u, cy + 1 * u),
                new PointF(cx - 4 * u,  cy + 9 * u),
                new PointF(cx + 13 * u, cy - 9 * u)
            });
                }
                else if (kind == AlertKind.Error)
                {
                    using var pen = new Pen(accent, 4.5f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(pen, cx - 10 * u, cy - 10 * u, cx + 10 * u, cy + 10 * u);
                    g.DrawLine(pen, cx + 10 * u, cy - 10 * u, cx - 10 * u, cy + 10 * u);
                }
                else
                {
                    using var f = new Font("Segoe UI", 22F, FontStyle.Bold);
                    TextRenderer.DrawText(g, kind == AlertKind.Info ? "i" : "!", f, ico.ClientRectangle, accent,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            };
            dlg.Controls.Add(ico);
            y += icoSize + S(14);

            // ── title ─────────────────────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = title,
                Font = titleFont,
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W, titleH),
                Location = new Point(0, y),
                TextAlign = ContentAlignment.MiddleCenter,
                UseCompatibleTextRendering = false
            });
            y += titleH + S(6);

            // ── message ───────────────────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = message,
                Font = msgFont,
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W - M * 2, msgH),
                Location = new Point(M, y),
                TextAlign = ContentAlignment.TopCenter,
                UseCompatibleTextRendering = false
            });
            y += msgH + S(20);

            // ── OK button: painted panel (smooth anti-aliased corners) ───────────────
            bool hot = false;
            var btnOk = new Panel
            {
                Size = new Size(W - M * 2, btnH),
                Location = new Point(M, y),
                BackColor = Color.FromArgb(22, 26, 36),        // matches dialog so corners blend
                Cursor = Cursors.Hand,
                TabStop = true
            };
            btnOk.Paint += (s, pe) =>
            {
                var g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = RoundedPath(new Rectangle(0, 0, btnOk.Width - 1, btnOk.Height - 1), S(10));
                using var fill = new SolidBrush(hot ? ControlPaint.Dark(accent, 0.1f) : accent);
                g.FillPath(fill, path);
                TextRenderer.DrawText(g, "OK", btnFont, btnOk.ClientRectangle, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            };
            btnOk.MouseEnter += (s, e) => { hot = true; btnOk.Invalidate(); };
            btnOk.MouseLeave += (s, e) => { hot = false; btnOk.Invalidate(); };
            btnOk.Click += (s, e) => dlg.Close();
            dlg.Controls.Add(btnOk);
            y += btnH + S(24);

            dlg.ClientSize = new Size(W, y);
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, S(16));

            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };

            // ── centre over the owner (payment dialog) or SalesForm ──────────────────
            Control ownerCtl = (owner as Control) ?? this;
            Rectangle ob = ownerCtl.RectangleToScreen(ownerCtl.ClientRectangle);
            dlg.Location = new Point(ob.X + (ob.Width - dlg.Width) / 2,
                                     ob.Y + (ob.Height - dlg.Height) / 2);

            dlg.ShowDialog(owner ?? this);
            dlg.Dispose();

            if (owner == null) FocusSearchBox();
        }

        // ══════════════════════════════════════════════════════════════════════
        //  EMPTY CHARGE ROW CONFIRMATION  (shown on Save)
        //  Returns true  → user chose "Remove & Continue"
        //          false → user cancelled
        // ══════════════════════════════════════════════════════════════════════
        private bool ShowEmptyChargeConfirmDialog(int emptyCount)
        {
            bool result = false;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(22, 26, 36),
                ShowInTaskbar = false,
                KeyPreview = true,
                AutoScaleMode = AutoScaleMode.None      // we do our own DPI scaling below
            };

            float scale = this.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * scale);

            int W = S(460), M = S(28);

            string body = emptyCount == 1
                ? "You clicked Add Charge but didn't select any charge.\nDo you want to remove the empty charge row and continue?"
                : $"You clicked Add Charge but {emptyCount} rows have no charge selected.\nDo you want to remove the empty charge rows and continue?";

            using var titleFont = new Font("Segoe UI", 13F, FontStyle.Bold);
            using var msgFont = new Font("Segoe UI", 10F);
            using var btnFont = new Font("Segoe UI", 10F, FontStyle.Bold);

            // heights come from the real font metrics, so nothing is clipped at any DPI
            int titleH = titleFont.Height + S(8);
            int msgH = TextRenderer.MeasureText(body, msgFont, new Size(W - M * 2, 0),
                             TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + S(8);
            int btnH = Math.Max(S(42), btnFont.Height + S(18));

            // orange accent bar
            dlg.Controls.Add(new Panel { Size = new Size(W, S(5)), Location = Point.Empty, BackColor = AccOrange });

            int y = S(28);

            // round icon, drawn by hand (no emoji glyph to clip)
            int icoSize = S(56);
            var ico = new Panel
            {
                Size = new Size(icoSize, icoSize),
                Location = new Point((W - icoSize) / 2, y),
                BackColor = Color.FromArgb(60, 45, 18)
            };
            ico.Region = MakeRoundedRegion(ico.Size, icoSize / 2);
            ico.Paint += (s, pe) =>
            {
                using var f = new Font("Segoe UI", 22F, FontStyle.Bold);
                TextRenderer.DrawText(pe.Graphics, "!", f, ico.ClientRectangle, AccOrange,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            };
            dlg.Controls.Add(ico);
            y += icoSize + S(14);

            dlg.Controls.Add(new Label
            {
                Text = "Empty charge row found",
                Font = titleFont,
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W, titleH),
                Location = new Point(0, y),
                TextAlign = ContentAlignment.MiddleCenter,
                UseCompatibleTextRendering = false
            });
            y += titleH + S(6);

            dlg.Controls.Add(new Label
            {
                Text = body,
                Font = msgFont,
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W - M * 2, msgH),
                Location = new Point(M, y),
                TextAlign = ContentAlignment.TopCenter
            });
            y += msgH + S(20);

            int gap = S(12);
            int btnW = (W - M * 2 - gap) / 2;

            var btnCancel = new Button
            {
                Text = "Cancel",
                Font = btnFont,
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(btnW, btnH),
                Location = new Point(M, y),
                Cursor = Cursors.Hand,
                UseCompatibleTextRendering = false
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Region = MakeRoundedRegion(btnCancel.Size, S(10));
            btnCancel.Click += (s, e) => { result = false; dlg.Close(); };

            var btnOk = new Button
            {
                Text = "Remove && Continue",           // && renders as a single &
                Font = btnFont,
                ForeColor = Color.White,
                BackColor = AccOrange,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(btnW, btnH),
                Location = new Point(M + btnW + gap, y),
                Cursor = Cursors.Hand,
                UseCompatibleTextRendering = false,
                UseMnemonic = true
            };
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Region = MakeRoundedRegion(btnOk.Size, S(10));
            btnOk.MouseEnter += (s, e) => btnOk.BackColor = ControlPaint.Dark(AccOrange, 0.1f);
            btnOk.MouseLeave += (s, e) => btnOk.BackColor = AccOrange;
            btnOk.Click += (s, e) => { result = true; dlg.Close(); };

            dlg.Controls.AddRange(new Control[] { btnCancel, btnOk });
            y += btnH + S(24);

            dlg.ClientSize = new Size(W, y);
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, S(16));

            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; btnOk.PerformClick(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; btnCancel.PerformClick(); }
            };
            dlg.Shown += (s, e) => btnOk.Focus();
            dlg.ShowDialog(this);

            return result;
        }

        private ToastForm _toast;
        private System.Windows.Forms.Timer _toastTimer;

        private void CloseToast()
        {
            _toastTimer?.Stop(); _toastTimer?.Dispose(); _toastTimer = null;
            if (_toast != null && !_toast.IsDisposed) _toast.Close();
            _toast = null;
        }

        // Non-blocking popup — does NOT take focus, so scanning/typing is never interrupted.
        private void ShowToast(string message, bool isError = true, int durationMs = 3500)
        {
            if (this.IsDisposed || !this.IsHandleCreated || !this.Visible) return;

            bool warn = message.TrimStart().StartsWith("⚠");
            Color accent = isError ? (warn ? AccOrange : AccRed) : AccGreen;

            CloseToast();

            const int W = 480;
            using var f = new Font("Segoe UI", 10F, FontStyle.Bold);
            int textW = W - 60;
            int textH = TextRenderer.MeasureText(message, f, new Size(textW, 0), TextFormatFlags.WordBreak).Height;
            int H = Math.Max(64, Math.Min(textH + 28, 220));

            var t = new ToastForm
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                BackColor = Color.FromArgb(30, 34, 46),
                ShowInTaskbar = false,
                Size = new Size(W, H),
                Cursor = Cursors.Hand
            };
            t.Region = MakeRoundedRegion(t.Size, 12);

            var bar = new Panel { Size = new Size(6, H), Location = Point.Empty, BackColor = accent };
            var lbl = new Label
            {
                Text = message,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(textW, H - 16),
                Location = new Point(18, 8),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var x = new Label
            {
                Text = "✕",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(28, 28),
                Location = new Point(W - 34, 4),
                TextAlign = ContentAlignment.MiddleCenter
            };
            t.Controls.AddRange(new Control[] { bar, lbl, x });
            t.Click += (s, e) => CloseToast();
            lbl.Click += (s, e) => CloseToast();
            x.Click += (s, e) => CloseToast();

            var owner = (this.TopLevelControl as Form) ?? this;
            Point pt = this.PointToScreen(new Point((this.ClientSize.Width - W) / 2, 70));
            t.Location = pt;

            _toast = t;
            t.Show(owner);

            _toastTimer = new System.Windows.Forms.Timer { Interval = durationMs };
            _toastTimer.Tick += (s, e) => CloseToast();
            _toastTimer.Start();
        }
        private void BuildChargesButton()
        {
            btnCharges = new Button
            {
                Text = "➕ Charges",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(55, 60, 78),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(120, 28),
                Cursor = Cursors.Hand,
                Name = "btnCharges"
            };
            btnCharges.FlatAppearance.BorderSize = 0;
            btnCharges.Click += (s, e) => ShowChargesDialog();
            panelFooterBar.Controls.Add(btnCharges);
            RefreshChargesButtonLabel();
        }

        private void RefreshChargesButtonLabel()
        {
            if (btnCharges == null) return;

            bool hasItems = _cart.Count > 0 && _cart.Any(i => i.Qty > 0);
            btnCharges.Enabled = hasItems;

            decimal total = CompanyChargesTotal();
            btnCharges.Text = _charges.Count == 0 ? "➕ Charges"
                : (_chargesAllocated ? $"✓ Charges {Fmt(total)}" : $"⚠ Charges {Fmt(total)}");

            if (!hasItems)
            {
                // Disabled look
                btnCharges.BackColor = Color.FromArgb(30, 36, 52);
                btnCharges.ForeColor = Color.FromArgb(90, 100, 120);
                btnCharges.Cursor = Cursors.Default;
                btnCharges.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 36, 52);
                return;
            }

            btnCharges.Cursor = Cursors.Hand;
            btnCharges.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 76, 96);
            btnCharges.BackColor = _charges.Count == 0 ? Color.FromArgb(38, 52, 80)
                : (_chargesAllocated ? AccGreen : AccOrange);
            btnCharges.ForeColor = Color.White;
        }

        private void RefreshSaleTypeToggleVisual()
        {
            if (_btnNormalSaleToggle == null || _btnCreditSaleToggle == null) return;
            Color off = Color.FromArgb(18, 27, 46);

            if (_isCreditSale)
            {
                _btnCreditSaleToggle.BackColor = AccPurple; _lblCreditSaleToggle.ForeColor = Color.White;
                _btnNormalSaleToggle.BackColor = off; _lblNormalSaleToggle.ForeColor = TextMuted;
            }
            else
            {
                _btnNormalSaleToggle.BackColor = AccGreen; _lblNormalSaleToggle.ForeColor = Color.White;
                _btnCreditSaleToggle.BackColor = off; _lblCreditSaleToggle.ForeColor = TextMuted;
            }
        }

        private void StyleDialog(Form dlg, int radius = 14)
        {
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, radius + 2);
            dlg.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(Color.FromArgb(60, 78, 112), 1.5f);
                using var path = RoundedPath(new Rectangle(0, 0, dlg.Width - 1, dlg.Height - 1), radius);
                pe.Graphics.DrawPath(pen, path);
            };
        }

        private Dictionary<string, int> _nameToItemId = new(StringComparer.OrdinalIgnoreCase);

        private async Task LoadBankAccountsAsync()
        {
            try
            {
                _bankAccounts = await SalesOrderApi.GetAllBanksAsync(_companyId).ConfigureAwait(true);
                Debug.WriteLine($"LoadBankAccountsAsync: {_bankAccounts.Count} bank accounts loaded.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadBankAccountsAsync: " + ex.Message);
            }
        }
        private async Task LoadChargesMasterAsync()
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(15);
                var resp = await http.GetAsync($"{ApiBaseUrl}/api/charges/by-company?companyId={_companyId}")
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return;

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);
                JsonElement arr = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? d : root;

                _chargesMaster = JsonSerializer.Deserialize<List<ChargeDto>>(arr.GetRawText(), opts) ?? new();
            }
            catch (Exception ex) { Debug.WriteLine("LoadChargesMasterAsync: " + ex.Message); }
        }
        private List<CurrencyDto> _currencies = new();
        private List<ExchangeRateRow> _exchangeRates = new();

        private class ExchangeRateRow
        {
            public int CurrencyId;
            public decimal Rate;
            public DateTime EffectiveDate;
            public bool Active = true;
        }

        private static string CurrencyLabel(CurrencyDto c) =>
            $"{(string.IsNullOrWhiteSpace(c.CurrencyCode) ? c.CurrencySymbol : c.CurrencyCode)} {c.CurrencyName}".Trim();

        private static bool GetBoolProp(JsonElement el, bool dflt, params string[] names)
        {
            foreach (var p in el.EnumerateObject())
                foreach (var n in names)
                    if (string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase))
                    {
                        if (p.Value.ValueKind == JsonValueKind.True) return true;
                        if (p.Value.ValueKind == JsonValueKind.False) return false;
                        if (p.Value.ValueKind == JsonValueKind.Number) return p.Value.GetDecimal() != 0;
                        if (p.Value.ValueKind == JsonValueKind.String)
                        {
                            var s = p.Value.GetString() ?? "";
                            return s.Equals("true", StringComparison.OrdinalIgnoreCase)
                                || s.Equals("active", StringComparison.OrdinalIgnoreCase) || s == "1";
                        }
                    }
            return dflt;
        }

        // Unwraps { data: [...] } / { data: { data: [...] } } / plain [...]
        private static JsonElement UnwrapArray(JsonElement root)
        {
            JsonElement el = root;
            for (int i = 0; i < 3; i++)
            {
                if (el.ValueKind == JsonValueKind.Array) return el;
                if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("data", out var d)) el = d;
                else break;
            }
            return el;
        }

        private async Task LoadCurrenciesAsync()
        {
            var list = new List<CurrencyDto>();
            try
            {
                // React: companyId valid number → /api/Currency/{companyId}, else /api/Currency
                string url = _companyId > 0
                    ? $"{ApiBaseUrl}/api/Currency/{_companyId}"
                    : $"{ApiBaseUrl}/api/Currency";

                using var http = CreateAuthedClient(TimeSpan.FromSeconds(15));
                var resp = await http.GetAsync(url).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Debug.WriteLine($"LoadCurrenciesAsync: {url} → {(int)resp.StatusCode}");

                if (resp.IsSuccessStatusCode)
                {
                    var arr = UnwrapArray(JsonSerializer.Deserialize<JsonElement>(body));
                    if (arr.ValueKind == JsonValueKind.Array)
                    {
                        bool first = true;
                        foreach (var row in arr.EnumerateArray())
                        {
                            if (first) { Debug.WriteLine("Currency row sample: " + row.GetRawText()); first = false; }
                            if (row.ValueKind != JsonValueKind.Object) continue;

                            int id = (int)GetDecProp(row, "currencyID", "CurrencyID", "currencyId", "id");
                            if (id <= 0) continue;
                            list.Add(new CurrencyDto
                            {
                                CurrencyID = id,
                                CurrencyCode = GetStrProp(row, "currencyCode", "CurrencyCode"),
                                CurrencyName = GetStrProp(row, "currencyName", "CurrencyName"),
                                CurrencySymbol = GetStrProp(row, "currencySymbol", "CurrencySymbol")
                            });
                        }
                    }
                    else Debug.WriteLine("LoadCurrenciesAsync: response is not an array: " + body);
                }
                else Debug.WriteLine("LoadCurrenciesAsync body: " + body);
            }
            catch (Exception ex) { Debug.WriteLine("LoadCurrenciesAsync: " + ex.Message); }

            // keep company currency selectable even when the API fails
            if (!list.Any(c => c.CurrencyID == _currencyId))
                list.Insert(0, new CurrencyDto
                {
                    CurrencyID = _currencyId,
                    CurrencySymbol = _currencySymbol,
                    CurrencyCode = _currencySymbol,
                    CurrencyName = ""
                });

            _currencies = list;
            Debug.WriteLine($"LoadCurrenciesAsync: {list.Count} currencies loaded.");
        }

        private async Task LoadExchangeRatesAsync()
        {
            try
            {
                string url = $"{ApiBaseUrl}/api/exchange-rate";

                using var http = CreateAuthedClient(TimeSpan.FromSeconds(15));
                var resp = await http.GetAsync(url).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Debug.WriteLine($"LoadExchangeRatesAsync: {url} → {(int)resp.StatusCode}");

                if (!resp.IsSuccessStatusCode)
                {
                    Debug.WriteLine("LoadExchangeRatesAsync body: " + body);
                    return;
                }

                var arr = UnwrapArray(JsonSerializer.Deserialize<JsonElement>(body));
                if (arr.ValueKind != JsonValueKind.Array)
                {
                    Debug.WriteLine("LoadExchangeRatesAsync: response is not an array: " + body);
                    return;
                }

                var rates = new List<ExchangeRateRow>();
                bool first = true;
                foreach (var row in arr.EnumerateArray())
                {
                    if (first) { Debug.WriteLine("ExchangeRate row sample: " + row.GetRawText()); first = false; }
                    if (row.ValueKind != JsonValueKind.Object) continue;

                    int curId = (int)GetDecProp(row,
                        "currencyID", "CurrencyID", "currencyId",
                        "fromCurrencyID", "FromCurrencyID", "fromCurrencyId");
                    decimal rate = GetDecProp(row, "exchangeRate", "ExchangeRate", "rate", "Rate");
                    if (curId <= 0 || rate <= 0) continue;

                    DateTime.TryParse(
                        GetStrProp(row, "effectiveDate", "EffectiveDate", "rateDate", "RateDate",
                                        "validFrom", "ValidFrom", "createdDate", "CreatedDate"),
                        out var dt);

                    rates.Add(new ExchangeRateRow
                    {
                        CurrencyId = curId,
                        Rate = rate,
                        EffectiveDate = dt,
                        Active = GetBoolProp(row, true, "status", "Status", "isActive", "IsActive", "active", "Active")
                    });
                }

                _exchangeRates = rates;
                RebuildCurrencyExRates();
                Debug.WriteLine($"LoadExchangeRatesAsync: {rates.Count} rates loaded.");
            }
            catch (Exception ex) { Debug.WriteLine("LoadExchangeRatesAsync: " + ex.Message); }
        }
         
        // Mirrors the useEffect in SalesOrderEntry.jsx that calls getCompanyById()
        // and picks baseCurrency ?? BaseCurrency ?? baseCurrencyID ?? BaseCurrencyID ?? currencyID ?? CurrencyID
        private async Task LoadCompanyCurrencyAsync()
        {
            try
            {
                if (_companyId <= 0) return;

                using var http = CreateAuthedClient(TimeSpan.FromSeconds(15));
                var resp = await http.GetAsync($"{ApiBaseUrl}/api/company/{_companyId}").ConfigureAwait(false);   // ⚠ adjust route
                if (!resp.IsSuccessStatusCode)
                {
                    Debug.WriteLine($"LoadCompanyCurrencyAsync: API returned {(int)resp.StatusCode}");
                    return;
                }

                var root = JsonSerializer.Deserialize<JsonElement>(
                    await resp.Content.ReadAsStringAsync().ConfigureAwait(false));

                // React: response?.data?.data ?? response?.data ?? response
                JsonElement company = root;
                if (company.ValueKind == JsonValueKind.Object && company.TryGetProperty("data", out var d1))
                {
                    company = d1;
                    if (company.ValueKind == JsonValueKind.Object && company.TryGetProperty("data", out var d2))
                        company = d2;
                }
                if (company.ValueKind != JsonValueKind.Object) return;

                int id = (int)GetDecProp(company,
                    "baseCurrency", "BaseCurrency",
                    "baseCurrencyID", "BaseCurrencyID",
                    "currencyID", "CurrencyID");

                if (id > 0)
                {
                    _currencyId = id;
                    Debug.WriteLine($"LoadCompanyCurrencyAsync: company currency id = {_currencyId}");
                }
            }
            catch (Exception ex) { Debug.WriteLine("LoadCompanyCurrencyAsync: " + ex.Message); }
        }
        private async Task LoadCurrencyContextAsync()
        {
            await LoadCompanyCurrencyAsync().ConfigureAwait(false);   // 1. company base currency id
            await LoadCurrenciesAsync().ConfigureAwait(false);        // 2. currency master
            await LoadExchangeRatesAsync().ConfigureAwait(false);     // 3. rates
            foreach (var ch in _charges)
                if (ch.CurrencyID <= 0 || ch.CurrencyID == 1) ch.CurrencyID = _currencyId;
            // Show the company currency's symbol, as React does
            var co = _currencies.FirstOrDefault(c => c.CurrencyID == _currencyId);
            string sym = co == null ? null
                : (!string.IsNullOrWhiteSpace(co.CurrencySymbol) ? co.CurrencySymbol : co.CurrencyCode);

            if (!string.IsNullOrWhiteSpace(sym) && this.IsHandleCreated && !this.IsDisposed)
                this.BeginInvoke(new Action(() =>
                {
                    _currencySymbol = sym;
                    RefreshCart();
                    UpdateTotals();
                    RefreshChargesButtonLabel();
                }));
        }
        private async Task LoadItemIdMapAsync()
        {
            try
            {
                var idByName = await SalesOrderApi.GetItemNameMapAsync().ConfigureAwait(true);

                if (idByName != null && idByName.Count > 0)
                {
                    _nameToItemId = idByName
                        .GroupBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);

                    Debug.WriteLine($"LoadItemIdMapAsync: {_nameToItemId.Count} item ids mapped (from API).");

                    // Persist for offline use
                    await SaveItemIdMapToLocalAsync(_nameToItemId).ConfigureAwait(true);
                    return;
                }

                throw new Exception("API returned empty item map.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadItemIdMapAsync (API failed): " + ex.Message);

                // ── Offline / API failure fallback — use last-known local snapshot ──
                _nameToItemId = await LoadItemIdMapFromLocalAsync().ConfigureAwait(true);
                Debug.WriteLine($"LoadItemIdMapAsync: {_nameToItemId.Count} item ids mapped (from local cache fallback).");
            }
        }

        private int ResolveItemId(string name, string barcode)
        {
            if (_nameToItemId.TryGetValue(name ?? "", out int id)) return id;
            return 0;   // unresolved — do NOT guess using barcode, it's not the same numbering
        }
        private void BuildCustomerSelectDropdown()
        {
            _cmbCustomer = new ComboBox
            {
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(20, 20, 24),
                FlatStyle = FlatStyle.Flat,
                DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = "CustomerName",
                ValueMember = "CustomerID",
                Size = new Size(panelDiscountCard.Width - 20, 36),
                Location = new Point(10, 8),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _cmbCustomer.SelectedIndexChanged += CmbCustomer_SelectedIndexChanged;

            panelDiscountCard.Controls.Add(_cmbCustomer);
            _cmbCustomer.BringToFront();
        }
        private void BuildTaxDropdown()
        {
            if (_cmbTax != null) return; // already built

            int comboTop = (_cmbCustomer?.Bottom ?? 8) + 8;

            _cmbTax = new ComboBox
            {
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                FlatStyle = FlatStyle.Flat,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Size = new Size(panelDiscountCard.Width - 20, 32),
                Location = new Point(10, comboTop),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };

            _cmbTax.Items.Add("No Tax");
            foreach (var t in _taxMaster)
                _cmbTax.Items.Add($"{t.TaxCode} ({t.TaxPercentage:F1}%)");

            _cmbTax.SelectedIndexChanged += (s, e) =>
            {
                int idx = _cmbTax.SelectedIndex;
                _selectedTax = (idx <= 0 || idx - 1 >= _taxMaster.Count) ? null : _taxMaster[idx - 1];
                _taxRate = (_selectedTax?.TaxPercentage ?? 0m) / 100m;
                UpdateTotals();
            };

            panelDiscountCard.Controls.Add(_cmbTax);
            _cmbTax.BringToFront();

            // ── Grow the panel to actually contain the new combo, and push
            //    whatever sits below it (Quick Add / Hot Items) down to match ──
            int neededHeight = _cmbTax.Bottom + 8;
            int delta = neededHeight - panelDiscountCard.Height;
            if (delta > 0)
            {
                panelDiscountCard.Height = neededHeight;

                if (panelHotItems != null
                    && panelHotItems.Parent == panelDiscountCard.Parent
                    && panelHotItems.Top >= panelDiscountCard.Top)
                {
                    panelHotItems.Top += delta;
                    panelHotItems.Height = Math.Max(60, panelHotItems.Height - delta);
                }
            }

            _cmbTax.SelectedIndex = 0;
            BuildSaleTypeToggle(); // set after layout so the change handler fires cleanly
        }

        private void BuildSaleTypeToggle()
        {
            if (_pnlSaleTypeToggle != null) return; // already built
            if (_cmbTax == null) return;

            int top = _cmbTax.Bottom + 10;

            _pnlSaleTypeToggle = new Panel
            {
                Size = new Size(panelDiscountCard.Width - 20, 36),
                Location = new Point(10, top),
                BackColor = Color.FromArgb(20, 22, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _pnlSaleTypeToggle.Region = MakeRoundedRegion(_pnlSaleTypeToggle.Size, 9);

            int halfW = _pnlSaleTypeToggle.Width / 2;

            _btnNormalSaleToggle = new Panel
            {
                Size = new Size(halfW, 36),
                Location = new Point(0, 0),
                BackColor = AccGreen,
                Cursor = Cursors.Hand
            };
            _lblNormalSaleToggle = new Label
            {
                Text = "💰 Payment",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            _btnNormalSaleToggle.Controls.Add(_lblNormalSaleToggle);

            _btnCreditSaleToggle = new Panel
            {
                Size = new Size(_pnlSaleTypeToggle.Width - halfW, 36),
                Location = new Point(halfW, 0),
                BackColor = Color.FromArgb(20, 22, 28),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lblCreditSaleToggle = new Label
            {
                Text = "🧾 Credit",              // shortened — "Sale" is redundant next to "Payment"
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            _btnCreditSaleToggle.Controls.Add(_lblCreditSaleToggle);

            EventHandler selectNormal = (s, e) => SetCreditSaleMode(false);
            EventHandler selectCredit = (s, e) => SetCreditSaleMode(true);

            _btnNormalSaleToggle.Click += selectNormal;
            _lblNormalSaleToggle.Click += selectNormal;
            _btnCreditSaleToggle.Click += selectCredit;
            _lblCreditSaleToggle.Click += selectCredit;

            _pnlSaleTypeToggle.Controls.Add(_btnNormalSaleToggle);
            _pnlSaleTypeToggle.Controls.Add(_btnCreditSaleToggle);
            panelDiscountCard.Controls.Add(_pnlSaleTypeToggle);
            _pnlSaleTypeToggle.BringToFront();

            RefreshSaleTypeToggleVisual();

            // Grow the panel to fit, push whatever sits below it down to match
            int neededHeight = _pnlSaleTypeToggle.Bottom + 8;
            int delta = neededHeight - panelDiscountCard.Height;
            if (delta > 0)
            {
                panelDiscountCard.Height = neededHeight;
                if (panelHotItems != null
                    && panelHotItems.Parent == panelDiscountCard.Parent
                    && panelHotItems.Top >= panelDiscountCard.Top)
                {
                    panelHotItems.Top += delta;
                    panelHotItems.Height = Math.Max(60, panelHotItems.Height - delta);
                }
            }   
        }
        private void BuildPaymentTermAndDeliveryControls()
        {
            if (_pnlOrderInfo != null) return;
            var host = panelTotalsCard?.Parent;          // panelRight
            if (host == null) return;
            float k = this.DeviceDpi / 96f;
            _pnlOrderInfo = new Panel
            {
                Dock = DockStyle.Top,
                Height = (int)(98 * k),
                BackColor = PanelDark,
                Padding = new Padding(12, 10, 12, 12)
            };
            _pnlOrderInfo.Paint += PaintDarkCard;

            var title = new Label
            {
                Text = "ORDER DETAILS",
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 18,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var tbl = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                ColumnCount = 2,
                RowCount = 1
            };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var termCell = BuildPickerField("PAYMENT TERM", "🧾", AccPurple,
                out _lblPaymentTermValue, ShowPaymentTermMenu);
            var dateCell = BuildPickerField("DELIVERY DATE", "📅", AccBlue,
                out _lblDeliveryValue, ShowDeliveryCalendar);
            termCell.Margin = new Padding(0, 0, 6, 0);
            dateCell.Margin = new Padding(6, 0, 0, 0);
            tbl.Controls.Add(termCell, 0, 0);
            tbl.Controls.Add(dateCell, 1, 0);

            _pnlOrderInfo.Controls.Add(tbl);     // Fill
            _pnlOrderInfo.Controls.Add(title);   // Top

            // Put the card directly BELOW the totals card in dock order
            int totalsIdx = host.Controls.GetChildIndex(panelTotalsCard);
            host.Controls.Add(_pnlOrderInfo);
            host.Controls.SetChildIndex(_pnlOrderInfo, totalsIdx);

            SetDeliveryDate(_deliveryDate);
            UpdatePaymentTermLabel();
        }

        // ── Reusable "caption + dark rounded picker box" ───────────────────────────
        private Control BuildPickerField(string caption, string icon, Color accent,
                                   out Label valueLbl, Action<Control> onClick)
        {
            float k = this.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * k);

            var cell = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };

            var cap = new Label
            {
                Text = caption,
                Font = new Font("Segoe UI", 7F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = false,
                Dock = DockStyle.Top,
                Height = S(16),
                TextAlign = ContentAlignment.BottomLeft
            };

            var box = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(36),
                BackColor = InputBg,
                Cursor = Cursors.Hand
            };
            bool hot = false;
            box.SizeChanged += (s, e) =>
            {
                box.Region?.Dispose();
                if (box.Width > 0 && box.Height > 0)
                    box.Region = MakeRoundedRegion(box.Size, 8);
            };
            box.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(hot ? accent : Border, hot ? 1.8f : 1f);
                using var path = RoundedPath(new Rectangle(1, 1, box.Width - 3, box.Height - 3), 8);
                pe.Graphics.DrawPath(pen, path);
            };

            var val = new Label
            {
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand
            };
            var ico = new Label
            {
                Text = icon,
                Font = new Font("Segoe UI Emoji", 10F),
                ForeColor = accent,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = false,
                UseCompatibleTextRendering = false,
                Dock = DockStyle.Left,
                Width = S(34),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            var chev = new Label
            {
                Text = "▾",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = false,
                UseCompatibleTextRendering = false,
                Dock = DockStyle.Right,
                Width = S(28),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };

            box.Controls.Add(val);    // Fill – added first, laid out last
            box.Controls.Add(ico);
            box.Controls.Add(chev);

            void SetHot(bool on) { hot = on; box.Invalidate(); }
            foreach (Control c in new Control[] { box, val, ico, chev })
            {
                c.MouseEnter += (s, e) => SetHot(true);
                c.MouseLeave += (s, e) => SetHot(box.ClientRectangle.Contains(box.PointToClient(Cursor.Position)));
                c.Click += (s, e) => onClick(box);
            }

            cell.Controls.Add(box);   // added first
            cell.Controls.Add(cap);   // added last, so it docks at the very top
            valueLbl = val;
            return cell;
        }

        // ── Payment term dropdown (dark) ───────────────────────────────────────────
        private void ShowPaymentTermMenu(Control anchor)
        {
            _termMenu?.Dispose();
            _termMenu = new ContextMenuStrip
            {
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false },
                BackColor = Color.FromArgb(24, 34, 56),
                ForeColor = TextWhite,
                MinimumSize = new Size(anchor.Width, 0)
            };

            void AddItem(string text, PaymentTermDto term)
            {
                bool selected = (term == null && _selectedPaymentTerm == null)
                             || (term != null && _selectedPaymentTerm?.PaymentTermID == term.PaymentTermID);
                var it = new ToolStripMenuItem((selected ? "✓  " : "     ") + text)
                {
                    ForeColor = term == null ? TextMuted : TextWhite,
                    BackColor = Color.FromArgb(24, 34, 56),
                    Padding = new Padding(4, 6, 4, 6)
                };
                it.Click += (s, e) => { _selectedPaymentTerm = term; UpdatePaymentTermLabel(); };
                _termMenu.Items.Add(it);
            }

            AddItem("— None —", null);
            foreach (var t in _paymentTerms) AddItem(t.Description, t);

            _termMenu.Show(anchor, new Point(0, anchor.Height + 2));
        }

        private class DarkMenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Color.FromArgb(24, 34, 56);
            public override Color ImageMarginGradientBegin => Color.FromArgb(24, 34, 56);
            public override Color ImageMarginGradientMiddle => Color.FromArgb(24, 34, 56);
            public override Color ImageMarginGradientEnd => Color.FromArgb(24, 34, 56);
            public override Color MenuItemSelected => Color.FromArgb(45, 110, 255);
            public override Color MenuItemBorder => Color.FromArgb(45, 110, 255);
            public override Color MenuBorder => Color.FromArgb(45, 60, 90);
        }

        // ── Delivery date calendar popup ───────────────────────────────────────────
        private class BufferedPanel : Panel
        {
            public BufferedPanel() { DoubleBuffered = true; }
        }

        private void ShowDeliveryCalendar(Control anchor)
        {
            float k = this.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * k);

            int pad = S(10), headH = S(36), dowH = S(24), cell = S(34);
            DateTime today = DateTime.Today;
            DateTime shown = new DateTime(_deliveryDate.Year, _deliveryDate.Month, 1);
            int hover = -1;
            Color bg = Color.FromArgb(24, 34, 56);

            var pnl = new BufferedPanel
            {
                BackColor = bg,
                Size = new Size(pad * 2 + cell * 7, pad * 2 + headH + dowH + cell * 6)
            };

            // AutoClose = closes on any outside click / Esc, never on hover
            var dd = new ToolStripDropDown
            {
                AutoClose = true,
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                BackColor = bg,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false }
            };
            var host = new ToolStripControlHost(pnl)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false,
                Size = pnl.Size
            };
            dd.Items.Add(host);

            Rectangle PrevRect() => new Rectangle(pad, pad, S(36), headH);
            Rectangle NextRect() => new Rectangle(pnl.Width - pad - S(36), pad, S(36), headH);
            int GridTop() => pad + headH + dowH;
            DateTime GridStart() => shown.AddDays(-(int)shown.DayOfWeek);

            int HitCell(Point p)
            {
                int x = p.X - pad, y = p.Y - GridTop();
                if (x < 0 || y < 0) return -1;
                int c = x / cell, r = y / cell;
                if (c > 6 || r > 5) return -1;
                return r * 7 + c;
            }
            bool Selectable(DateTime d) => d.Month == shown.Month && d >= today;

            pnl.Paint += (s, pe) =>
            {
                var g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using var hFont = new Font("Segoe UI", 10.5F, FontStyle.Bold);
                using var dFont = new Font("Segoe UI", 9F, FontStyle.Bold);
                using var wFont = new Font("Segoe UI", 8F, FontStyle.Bold);
                using var aFont = new Font("Segoe UI", 14F, FontStyle.Bold);

                using (var pen = new Pen(Border, 1f))
                    g.DrawRectangle(pen, 0, 0, pnl.Width - 1, pnl.Height - 1);

                var title = new Rectangle(pad + S(36), pad, pnl.Width - pad * 2 - S(72), headH);
                using (var b = new SolidBrush(TextWhite))
                    g.DrawString(shown.ToString("MMMM yyyy"), hFont, b, title, center);

                bool canPrev = shown > new DateTime(today.Year, today.Month, 1);
                using (var bp = new SolidBrush(canPrev ? TextWhite : Color.FromArgb(70, 80, 100)))
                    g.DrawString("‹", aFont, bp, PrevRect(), center);
                using (var bn = new SolidBrush(TextWhite))
                    g.DrawString("›", aFont, bn, NextRect(), center);

                string[] dow = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
                using (var b = new SolidBrush(TextMuted))
                    for (int c = 0; c < 7; c++)
                        g.DrawString(dow[c], wFont, b,
                            new Rectangle(pad + c * cell, pad + headH, cell, dowH), center);

                DateTime start = GridStart();
                for (int i = 0; i < 42; i++)
                {
                    DateTime d = start.AddDays(i);
                    if (d.Month != shown.Month) continue;

                    var r = new Rectangle(pad + (i % 7) * cell + 2, GridTop() + (i / 7) * cell + 2, cell - 4, cell - 4);
                    bool ok = Selectable(d);
                    bool sel = d == _deliveryDate;

                    if (sel)
                        using (var b = new SolidBrush(AccBlue))
                        using (var path = RoundedPath(r, S(7)))
                            g.FillPath(b, path);
                    else if (ok && i == hover)
                        using (var b = new SolidBrush(Color.FromArgb(45, 60, 95)))
                        using (var path = RoundedPath(r, S(7)))
                            g.FillPath(b, path);

                    if (d == today && !sel)
                        using (var pen = new Pen(AccBlue, 1.5f))
                        using (var path = RoundedPath(r, S(7)))
                            g.DrawPath(pen, path);

                    using var fb = new SolidBrush(sel ? Color.White : ok ? TextWhite : Color.FromArgb(75, 85, 105));
                    g.DrawString(d.Day.ToString(), dFont, fb, r, center);
                }
            };

            pnl.MouseMove += (s, e) =>
            {
                int h = HitCell(e.Location);
                bool overArrow = PrevRect().Contains(e.Location) || NextRect().Contains(e.Location);
                pnl.Cursor = (overArrow || (h >= 0 && Selectable(GridStart().AddDays(h)))) ? Cursors.Hand : Cursors.Default;
                if (h != hover) { hover = h; pnl.Invalidate(); }
            };
            pnl.MouseLeave += (s, e) => { hover = -1; pnl.Invalidate(); };

            pnl.MouseClick += (s, e) =>
            {
                if (PrevRect().Contains(e.Location))
                {
                    var prev = shown.AddMonths(-1);
                    if (prev >= new DateTime(today.Year, today.Month, 1)) { shown = prev; pnl.Invalidate(); }
                    return;
                }
                if (NextRect().Contains(e.Location)) { shown = shown.AddMonths(1); pnl.Invalidate(); return; }

                int h = HitCell(e.Location);
                if (h < 0) return;
                DateTime d = GridStart().AddDays(h);
                if (!Selectable(d)) return;

                SetDeliveryDate(d);
                dd.Close();
            };

            // opens directly below the Delivery Date box
            dd.Show(anchor, new Point(0, anchor.Height + 2));
        }

        private void SetDeliveryDate(DateTime d)
        {
            _deliveryDate = d.Date;
            if (_lblDeliveryValue != null)
                _lblDeliveryValue.Text = _deliveryDate.ToString("dd MMM yyyy");
        }

        private void UpdatePaymentTermLabel()
        {
            if (_lblPaymentTermValue == null) return;
            _lblPaymentTermValue.Text = _selectedPaymentTerm?.Description ?? "Select term";
            _lblPaymentTermValue.ForeColor = _selectedPaymentTerm == null ? TextMuted : TextWhite;
        }

        private void PopulatePaymentTermCombo()   // name kept: LoadPaymentTermsAsync already calls it
        {
            if (_selectedPaymentTerm != null)
                _selectedPaymentTerm = _paymentTerms.FirstOrDefault(t => t.PaymentTermID == _selectedPaymentTerm.PaymentTermID);
            UpdatePaymentTermLabel();
        }

        private void SelectPaymentTermById(int id)
        {
            _selectedPaymentTerm = id > 0 ? _paymentTerms.FirstOrDefault(t => t.PaymentTermID == id) : null;
            UpdatePaymentTermLabel();
        }


        private void SetCreditSaleMode(bool creditSale)
        {
            _isCreditSale = creditSale;
            _splitCash = 0m; _splitUpi = 0m; _splitCard = 0m; _numpadBuffer = "";
            _selectedBankAccount = null;

            RefreshSaleTypeToggleVisual();
            UpdateGrandTotalBigDisplay();

            ShowStatus(_isCreditSale
                ? "🧾 Credit Sale — Tender creates SO + Invoice only, no payment collected."
                : "Normal sale — payment will be collected in a popup at Tender.", true);
        }
        private const string DEFAULT_CUSTOMER_CODE = "WALKIN";   // ← adjust to match your real default customer code
        private static bool _offlineSchemaEnsured;
        private void EnsureOfflineSyncSchema()
        {
            if (_offlineSchemaEnsured) return;
            try
            {

                using var conn = new SQLiteConnection($"Data Source={_dbPath} ");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE IF NOT EXISTS D365ItemCache (
                        CompanyID     INTEGER NOT NULL,
                        Barcode       TEXT    NOT NULL,
                        ItemName      TEXT,
                        SellingPrice  REAL,
                        Category      TEXT,
                        LastSyncUtc   TEXT,
                        PRIMARY KEY (CompanyID, Barcode)
                    );

                    CREATE TABLE IF NOT EXISTS PendingSalesOrders (
                        PKId            INTEGER PRIMARY KEY AUTOINCREMENT,
                        CompanyID       INTEGER NOT NULL,
                        InvoiceNo       TEXT    NOT NULL,
                        PayloadJson     TEXT    NOT NULL,
                        CreatedUtc      TEXT    NOT NULL,
                        Synced          INTEGER NOT NULL DEFAULT 0,
                        LastAttemptUtc  TEXT,
                        LastError       TEXT
                    );
                    CREATE INDEX IF NOT EXISTS IX_PendingSalesOrders_Unsynced
                        ON PendingSalesOrders(CompanyID, Synced);
CREATE TABLE IF NOT EXISTS PendingSOInvoices (
    PKId            INTEGER PRIMARY KEY AUTOINCREMENT,
    CompanyID       INTEGER NOT NULL,
    SONumber        TEXT    NOT NULL,
    CreatedUtc      TEXT    NOT NULL,
    Synced          INTEGER NOT NULL DEFAULT 0,
    LastAttemptUtc  TEXT,
    LastError       TEXT
);
CREATE INDEX IF NOT EXISTS IX_PendingSOInvoices_Unsynced
    ON PendingSOInvoices(CompanyID, Synced);

CREATE TABLE IF NOT EXISTS PendingStockUpdates (
    PKId            INTEGER PRIMARY KEY AUTOINCREMENT,
    CompanyID       INTEGER NOT NULL,
    ItemID          INTEGER NOT NULL,
    SaleQty         REAL    NOT NULL,
    CreatedUtc      TEXT    NOT NULL,
    Synced          INTEGER NOT NULL DEFAULT 0,
    LastAttemptUtc  TEXT,
    LastError       TEXT
);
CREATE INDEX IF NOT EXISTS IX_PendingStockUpdates_Unsynced
    ON PendingStockUpdates(CompanyID, Synced);
CREATE TABLE IF NOT EXISTS StoreStockCache (
    CompanyID     INTEGER NOT NULL,
    ItemID        TEXT    NOT NULL,
    OnHandQty     REAL    NOT NULL DEFAULT 0,
    ReservedQty   REAL    NOT NULL DEFAULT 0,
    LastSyncUtc   TEXT,
    PRIMARY KEY (CompanyID, ItemID)
);
CREATE INDEX IF NOT EXISTS IX_StoreStockCache_Item
    ON StoreStockCache(CompanyID, ItemID);
CREATE TABLE IF NOT EXISTS D365ItemCache (
    CompanyID     INTEGER NOT NULL,
    Barcode       TEXT    NOT NULL,
    ItemName      TEXT,
    SellingPrice  REAL,
    Category      TEXT,
    BaseUOM       INTEGER NOT NULL DEFAULT 1,
    BaseUOMName   TEXT,
    PackUomJson   TEXT,
    LastSyncUtc   TEXT,
    PRIMARY KEY (CompanyID, Barcode)
);

CREATE TABLE IF NOT EXISTS UomMasterCache (
    CompanyID     INTEGER NOT NULL,
    UomId         INTEGER NOT NULL,
    UomDescription TEXT,
    LastSyncUtc   TEXT,
    PRIMARY KEY (CompanyID, UomId)
);
CREATE TABLE IF NOT EXISTS TaxMasterCache (
    CompanyID       INTEGER NOT NULL,
    TaxID           INTEGER NOT NULL,
    TaxCode         TEXT,
    TaxPercentage   REAL,
    LastSyncUtc     TEXT,
    PRIMARY KEY (CompanyID, TaxID)
);
CREATE TABLE IF NOT EXISTS ItemIdMapCache (
    CompanyID     INTEGER NOT NULL,
    ItemName      TEXT    NOT NULL,
    ItemID        INTEGER NOT NULL,
    LastSyncUtc   TEXT,
    PRIMARY KEY (CompanyID, ItemName)
);
CREATE TABLE IF NOT EXISTS CustomerCache (
    CompanyID INTEGER NOT NULL, 
CustomerID INTEGER NOT NULL,
    CustomerCode TEXT, 
CustomerName TEXT, 
Address TEXT, 
City TEXT, 
Country TEXT,
    Mobile TEXT, 
Email TEXT, 
Status INTEGER, 
LastSyncUtc TEXT,
    PRIMARY KEY (CompanyID, CustomerID)
);
CREATE INDEX IF NOT EXISTS IX_ItemIdMapCache_Name
    ON ItemIdMapCache(CompanyID, ItemName);
CREATE TABLE IF NOT EXISTS PendingCustomerPayments (
    PKId            INTEGER PRIMARY KEY AUTOINCREMENT,
    CompanyID       INTEGER NOT NULL,
    SONumber        TEXT    NOT NULL,
    PayloadJson     TEXT    NOT NULL,
    PaymentId       INTEGER,           -- filled once Save succeeds, so a retry doesn't double-save
    ModifiedBy      INTEGER NOT NULL,
    BankAccountId   INTEGER,
    CreatedUtc      TEXT    NOT NULL,
    Synced          INTEGER NOT NULL DEFAULT 0,
    LastAttemptUtc  TEXT,
    LastError       TEXT
);
CREATE INDEX IF NOT EXISTS IX_PendingCustomerPayments_Unsynced
    ON PendingCustomerPayments(CompanyID, Synced);";
                // Migrate older DBs that already have D365ItemCache without the new UOM columns.
                void TryAddColumn(string table, string columnDef)
                {
                    try
                    {
                        using var alter = conn.CreateCommand();
                        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {columnDef};";
                        alter.ExecuteNonQuery();
                    }
                    catch { /* column already exists — ignore, same pattern used elsewhere in this app */ }
                }
                // inside CREATE TABLE batch (CustomerCache is used by your code but missing here):
                // CREATE TABLE IF NOT EXISTS CustomerCache (
                //     CompanyID INTEGER NOT NULL, CustomerID INTEGER NOT NULL,
                //     CustomerCode TEXT, CustomerName TEXT, Address TEXT, City TEXT, Country TEXT,
                //     Mobile TEXT, Email TEXT, Status INTEGER, LastSyncUtc TEXT,
                //     PRIMARY KEY (CompanyID, CustomerID));

                cmd.ExecuteNonQuery();          // ← MOVE the batch execute BEFORE the TryAddColumn calls

                TryAddColumn("D365ItemCache", "BaseUOM INTEGER NOT NULL DEFAULT 1");
                TryAddColumn("D365ItemCache", "BaseUOMName TEXT");
                TryAddColumn("D365ItemCache", "PackUomJson TEXT");

                TryAddColumn("PendingSalesOrders", "Stage INTEGER NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "SONumber TEXT");
                TryAddColumn("PendingSalesOrders", "InvoiceId INTEGER");
                TryAddColumn("PendingSalesOrders", "PaymentId INTEGER");
                TryAddColumn("PendingSalesOrders", "CashAmt REAL NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "BankAmt REAL NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "CardAmt REAL NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "BankAccountId INTEGER");
                TryAddColumn("PendingSalesOrders", "BankAccountNo TEXT");
                TryAddColumn("PendingSalesOrders", "CustomerId INTEGER NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "GrandTotal REAL NOT NULL DEFAULT 0");
                TryAddColumn("PendingSalesOrders", "CreatedBy INTEGER NOT NULL DEFAULT 0");
                _offlineSchemaEnsured = true;
                _offlineSchemaEnsured = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("EnsureOfflineSyncSchema: " + ex.Message);
            }
        }

        private void StartStockSyncTimer()
        {
            if (_stockSyncTimer != null) return;

            _stockSyncTimer = new System.Windows.Forms.Timer { Interval = STOCK_SYNC_INTERVAL_MS };
            _stockSyncTimer.Tick += async (s, e) => await RefreshStockCacheAsync().ConfigureAwait(true);
            _stockSyncTimer.Start();
        }

        private async Task RefreshStockCacheAsync()
        {
            if (_stockSyncInProgress) return;
            if (!GetOnline()) return; // don't bother trying while offline — next tick will retry

            _stockSyncInProgress = true;
            try
            {
                await LoadStockCacheAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("RefreshStockCacheAsync: " + ex.Message);
            }
            finally
            {
                _stockSyncInProgress = false;
            }
        }
        private async Task SaveCustomersToLocalCacheAsync(List<CustomerFullDto> customers)
        {
            if (customers == null || customers.Count == 0) return;
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM CustomerCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");
                    foreach (var c in customers)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO CustomerCache
                        (CompanyID, CustomerID, CustomerCode, CustomerName, Address, City, Country, Mobile, Email, Status, LastSyncUtc)
                    VALUES (@cid, @id, @code, @name, @addr, @city, @country, @mobile, @email, @status, @sync)
                    ON CONFLICT(CompanyID, CustomerID) DO UPDATE SET
                        CustomerCode = excluded.CustomerCode,
                        CustomerName = excluded.CustomerName,
                        Address      = excluded.Address,
                        City         = excluded.City,
                        Country      = excluded.Country,
                        Mobile       = excluded.Mobile,
                        Email        = excluded.Email,
                        Status       = excluded.Status,
                        LastSyncUtc  = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@id", c.CustomerID);
                        ins.Parameters.AddWithValue("@code", c.CustomerCode ?? "");
                        ins.Parameters.AddWithValue("@name", c.CustomerName ?? "");
                        ins.Parameters.AddWithValue("@addr", c.Address ?? "");
                        ins.Parameters.AddWithValue("@city", c.City ?? "");
                        ins.Parameters.AddWithValue("@country", c.Country ?? "");
                        ins.Parameters.AddWithValue("@mobile", c.Mobile ?? "");
                        ins.Parameters.AddWithValue("@email", c.Email ?? "");
                        ins.Parameters.AddWithValue("@status", c.Status ? 1 : 0);
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveCustomersToLocalCacheAsync: cached {customers.Count} customers.");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveCustomersToLocalCacheAsync: " + ex.Message);
            }
        }

        private async Task<List<CustomerFullDto>> LoadCustomersFromLocalCacheAsync()
        {
            var list = new List<CustomerFullDto>();
            try
            {
                EnsureOfflineSyncSchema();
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT CustomerID, CustomerCode, CustomerName, Address, City, Country, Mobile, Email, Status
                FROM CustomerCache
                WHERE CompanyID = @cid AND Status = 1
                ORDER BY CustomerName;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        list.Add(new CustomerFullDto
                        {
                            CustomerID = rdr.IsDBNull(0) ? 0 : rdr.GetInt32(0),
                            CustomerCode = rdr.IsDBNull(1) ? "" : rdr.GetString(1),
                            CustomerName = rdr.IsDBNull(2) ? "" : rdr.GetString(2),
                            Address = rdr.IsDBNull(3) ? "" : rdr.GetString(3),
                            City = rdr.IsDBNull(4) ? "" : rdr.GetString(4),
                            Country = rdr.IsDBNull(5) ? "" : rdr.GetString(5),
                            Mobile = rdr.IsDBNull(6) ? "" : rdr.GetString(6),
                            Email = rdr.IsDBNull(7) ? "" : rdr.GetString(7),
                            Status = rdr.IsDBNull(8) ? true : rdr.GetInt32(8) == 1
                        });
                    }
                }).ConfigureAwait(false);

                Debug.WriteLine($"LoadCustomersFromLocalCacheAsync: {list.Count} customers loaded from cache.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadCustomersFromLocalCacheAsync: " + ex.Message);
            }
            return list;
        }
        private async Task LoadUomMasterAsync()
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(15);
                var resp = await http.GetAsync($"{ApiBaseUrl}/api/uom").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    await LoadUomMasterFromLocalAsync().ConfigureAwait(false);
                    return;
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);
                JsonElement arr = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? d : root;

                _uomMaster = JsonSerializer.Deserialize<List<UomDto>>(arr.GetRawText(), opts) ?? new();
                Debug.WriteLine($"LoadUomMasterAsync: {_uomMaster.Count} UOMs loaded.");

                await SaveUomMasterToLocalAsync(_uomMaster).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadUomMasterAsync: " + ex.Message);
                await LoadUomMasterFromLocalAsync().ConfigureAwait(false);
            }
        }

        private async Task SaveUomMasterToLocalAsync(List<UomDto> uoms)
        {
            if (uoms == null || uoms.Count == 0) return;
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM UomMasterCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");
                    foreach (var u in uoms)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO UomMasterCache (CompanyID, UomId, UomDescription, LastSyncUtc)
                    VALUES (@cid, @id, @desc, @sync)
                    ON CONFLICT(CompanyID, UomId) DO UPDATE SET
                        UomDescription = excluded.UomDescription,
                        LastSyncUtc    = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@id", u.UomId);
                        ins.Parameters.AddWithValue("@desc", u.UomDescription ?? "");
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveUomMasterToLocalAsync: persisted {uoms.Count} UOMs.");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveUomMasterToLocalAsync: " + ex.Message);
            }
        }
        private async Task SaveItemIdMapToLocalAsync(Dictionary<string, int> nameToId)
        {
            if (nameToId == null || nameToId.Count == 0) return;
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM ItemIdMapCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");
                    foreach (var kvp in nameToId)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO ItemIdMapCache (CompanyID, ItemName, ItemID, LastSyncUtc)
                    VALUES (@cid, @name, @id, @sync)
                    ON CONFLICT(CompanyID, ItemName) DO UPDATE SET
                        ItemID      = excluded.ItemID,
                        LastSyncUtc = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@name", kvp.Key);
                        ins.Parameters.AddWithValue("@id", kvp.Value);
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveItemIdMapToLocalAsync: persisted {nameToId.Count} item-id mappings.");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveItemIdMapToLocalAsync: " + ex.Message);
            }
        }

        private async Task<Dictionary<string, int>> LoadItemIdMapFromLocalAsync()
        {
            var loaded = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                EnsureOfflineSyncSchema();
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT ItemName, ItemID FROM ItemIdMapCache
                WHERE CompanyID = @cid;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        string name = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                        int id = rdr.IsDBNull(1) ? 0 : rdr.GetInt32(1);
                        if (!string.IsNullOrWhiteSpace(name) && id > 0)
                            loaded[name] = id;
                    }
                }).ConfigureAwait(false);

                Debug.WriteLine($"LoadItemIdMapFromLocalAsync: {loaded.Count} item-id mappings loaded from local snapshot.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadItemIdMapFromLocalAsync: " + ex.Message);
            }
            return loaded;
        }
        private async Task LoadUomMasterFromLocalAsync()
        {
            try
            {
                EnsureOfflineSyncSchema();
                var loaded = new List<UomDto>();

                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT UomId, UomDescription FROM UomMasterCache
                WHERE CompanyID = @cid ORDER BY UomId;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        loaded.Add(new UomDto
                        {
                            UomId = rdr.GetInt32(0),
                            UomDescription = rdr.IsDBNull(1) ? "" : rdr.GetString(1)
                        });
                    }
                }).ConfigureAwait(false);

                if (loaded.Count > 0)
                {
                    _uomMaster = loaded;
                    Debug.WriteLine($"LoadUomMasterFromLocalAsync: {loaded.Count} UOMs loaded from local snapshot.");
                }
                else
                {
                    Debug.WriteLine("LoadUomMasterFromLocalAsync: no local UOM snapshot found.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadUomMasterFromLocalAsync: " + ex.Message);
            }
        }

        private async Task SaveTaxMasterToLocalAsync(List<TaxDto> taxes)
        {
            if (taxes == null || taxes.Count == 0) return;
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM TaxMasterCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");
                    foreach (var t in taxes)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO TaxMasterCache (CompanyID, TaxID, TaxCode, TaxPercentage, LastSyncUtc)
                    VALUES (@cid, @id, @code, @pct, @sync)
                    ON CONFLICT(CompanyID, TaxID) DO UPDATE SET
                        TaxCode       = excluded.TaxCode,
                        TaxPercentage = excluded.TaxPercentage,
                        LastSyncUtc   = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@id", t.TaxId);
                        ins.Parameters.AddWithValue("@code", t.TaxCode ?? "");
                        ins.Parameters.AddWithValue("@pct", t.TaxPercentage);
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveTaxMasterToLocalAsync: persisted {taxes.Count} taxes.");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveTaxMasterToLocalAsync: " + ex.Message);
            }
        }

        private async Task LoadTaxMasterFromLocalAsync()
        {
            try
            {
                EnsureOfflineSyncSchema();
                var loaded = new List<TaxDto>();

                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT TaxID, TaxCode, TaxPercentage FROM TaxMasterCache
                WHERE CompanyID = @cid ORDER BY TaxCode;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        loaded.Add(new TaxDto
                        {
                            TaxId = rdr.IsDBNull(0) ? 0 : rdr.GetInt32(0),
                            TaxCode = rdr.IsDBNull(1) ? "" : rdr.GetString(1),
                            TaxPercentage = rdr.IsDBNull(2) ? 0m : Convert.ToDecimal(rdr.GetDouble(2))
                        });
                    }
                }).ConfigureAwait(false);

                if (loaded.Count > 0)
                {
                    _taxMaster = loaded;
                    Debug.WriteLine($"LoadTaxMasterFromLocalAsync: {loaded.Count} taxes loaded from local snapshot.");
                }
                else
                {
                    Debug.WriteLine("LoadTaxMasterFromLocalAsync: no local tax snapshot found.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadTaxMasterFromLocalAsync: " + ex.Message);
            }
        }

        private async Task LoadTaxMasterAsync()
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(15);
                // RIGHT — matches [HttpGet("by-company")] GetByCompany(int companyId)
                var resp = await http.GetAsync($"{ApiBaseUrl}/api/tax/by-company?companyId={_companyId}").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    await LoadTaxMasterFromLocalAsync().ConfigureAwait(false);
                    this.BeginInvoke(new Action(BuildTaxDropdown));
                    return;
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);
                JsonElement arr = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? d : root;

                _taxMaster = JsonSerializer.Deserialize<List<TaxDto>>(arr.GetRawText(), opts) ?? new();
                Debug.WriteLine($"LoadTaxMasterAsync: {_taxMaster.Count} taxes loaded.");

                await SaveTaxMasterToLocalAsync(_taxMaster).ConfigureAwait(false);

                this.BeginInvoke(new Action(BuildTaxDropdown));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadTaxMasterAsync: " + ex.Message);
                await LoadTaxMasterFromLocalAsync().ConfigureAwait(false);
                this.BeginInvoke(new Action(BuildTaxDropdown));
            }
        }
        private async Task SaveCatalogToLocalCacheAsync(List<Product> catalog)
        {
            if (catalog == null || catalog.Count == 0) return;

            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();

                    using var conn = new SqliteConnection($"Data Source={_dbPath}");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM D365ItemCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");

                    foreach (var p in catalog)
                    {
                        if (string.IsNullOrWhiteSpace(p.Barcode)) continue;

                        // Serialize pack-size UOMs (everything beyond the base UOM) as JSON
                        string packJson = "";
                        try
                        {
                            var packOnly = (p.AvailableUOMs ?? new List<UomDto>())
                                .Where(u => u.UomId != p.UOM)
                                .ToList();
                            packJson = JsonSerializer.Serialize(packOnly);
                        }
                        catch { packJson = "[]"; }

                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO D365ItemCache
                        (CompanyID, Barcode, ItemName, SellingPrice, Category, BaseUOM, BaseUOMName, PackUomJson, LastSyncUtc)
                    VALUES
                        (@cid, @bc, @name, @price, @cat, @uom, @uomName, @packJson, @sync)
                    ON CONFLICT(CompanyID, Barcode) DO UPDATE SET
                        ItemName     = excluded.ItemName,
                        SellingPrice = excluded.SellingPrice,
                        Category     = excluded.Category,
                        BaseUOM      = excluded.BaseUOM,
                        BaseUOMName  = excluded.BaseUOMName,
                        PackUomJson  = excluded.PackUomJson,
                        LastSyncUtc  = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@bc", p.Barcode);
                        ins.Parameters.AddWithValue("@name", p.Name ?? "");
                        ins.Parameters.AddWithValue("@price", p.Price);
                        ins.Parameters.AddWithValue("@cat", p.Category ?? "");
                        ins.Parameters.AddWithValue("@uom", p.UOM > 0 ? p.UOM : 1);
                        ins.Parameters.AddWithValue("@uomName",
                            p.AvailableUOMs?.FirstOrDefault(u => u.UomId == p.UOM)?.UomDescription ?? "");
                        ins.Parameters.AddWithValue("@packJson", packJson);
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveCatalogToLocalCacheAsync: cached {catalog.Count} products (with UOM).");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveCatalogToLocalCacheAsync: " + ex.Message);
            }
        }
        private async Task LoadProductsFromLocalCacheAsync()
        {
            try
            {
                EnsureOfflineSyncSchema();

                // Make sure we have a UOM master to display names, even offline.
                if (_uomMaster == null || _uomMaster.Count == 0)
                    await LoadUomMasterFromLocalAsync().ConfigureAwait(true);

                var localCatalog = new List<Product>();
                var localMap = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);

                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT Barcode, ItemName, SellingPrice, Category, BaseUOM, BaseUOMName, PackUomJson
                FROM D365ItemCache
                WHERE CompanyID = @cid
                ORDER BY ItemName;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        string barcode = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                        if (string.IsNullOrWhiteSpace(barcode)) continue;

                        decimal itemPrice = rdr.IsDBNull(2) ? 0m : Convert.ToDecimal(rdr.GetDouble(2));   // ← read early
                        int baseUom = rdr.IsDBNull(4) ? 1 : rdr.GetInt32(4);
                        string baseUomName = rdr.IsDBNull(5) ? "" : rdr.GetString(5);
                        string packJson = rdr.IsDBNull(6) ? "" : rdr.GetString(6);

                        var availableUOMs = new List<UomDto>
    {
        new UomDto { UomId = baseUom, UomDescription = baseUomName, UnitsPerPack = 1, RetailPrice = itemPrice }
    };

                        if (!string.IsNullOrWhiteSpace(packJson))
                        {
                            try
                            {
                                var packs = JsonSerializer.Deserialize<List<UomDto>>(packJson);
                                if (packs != null) availableUOMs.AddRange(packs);   // pack UOMs already carry RetailPrice/UnitsPerPack from cache
                            }
                            catch { /* ignore malformed pack JSON */ }
                        }

                        var prod = new Product
                        {
                            Barcode = barcode,
                            Name = rdr.IsDBNull(1) ? "Unknown" : rdr.GetString(1),
                            Price = itemPrice,
                            Category = rdr.IsDBNull(3) ? "General" : rdr.GetString(3),
                            UOM = baseUom,
                            AvailableUOMs = availableUOMs
                        };
                        // ...rest unchanged

                        localCatalog.Add(prod);
                        string padded = barcode.PadLeft(13, '0');
                        if (!localMap.ContainsKey(barcode)) localMap[barcode] = prod;
                        if (!localMap.ContainsKey(padded)) localMap[padded] = prod;
                    }
                }).ConfigureAwait(false);

                if (localCatalog.Count == 0)
                {
                    Debug.WriteLine("LoadProductsFromLocalCacheAsync: cache empty, falling back to legacy Item table.");
                    await LoadProductsFromSQLite().ConfigureAwait(true);
                    return;
                }

                _catalog = localCatalog;
                _barcodeMap = localMap;
                _lastProductApiRefreshUtc = DateTime.UtcNow;   

                _nameToItemId = await LoadItemIdMapFromLocalAsync().ConfigureAwait(true);   // local only; the API refresh fixes it later
                foreach (var p in _catalog)
                    p.ItemId = ResolveItemId(p.Name, p.Barcode);

                this.BeginInvoke(new Action(() =>
                {
                    BuildAutocomplete();
                    BuildHotItems();
                    ShowStatus($"✓ {localCatalog.Count} products loaded (local cache).", true);
                    SetD365Mode(true);
                }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadProductsFromLocalCacheAsync: " + ex.Message);
                ShowStatus("Local product cache load failed: " + ex.Message, false);
            }
        }
        private System.Windows.Forms.Timer _hotRebuildTimer;

        private void RequestHotItemsRebuild()
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            if (this.InvokeRequired) { this.BeginInvoke(new Action(RequestHotItemsRebuild)); return; }

            if (_hotRebuildTimer == null)
            {
                _hotRebuildTimer = new System.Windows.Forms.Timer { Interval = 250 };
                _hotRebuildTimer.Tick += (s, e) => { _hotRebuildTimer.Stop(); BuildHotItems(); };
            }
            _hotRebuildTimer.Stop();
            _hotRebuildTimer.Start();
        }
        private void StartProductSyncTimer()
        {
            if (_productSyncTimer != null) return; // already running

            _productSyncTimer = new System.Windows.Forms.Timer { Interval = PRODUCT_SYNC_INTERVAL_MS };
            _productSyncTimer.Tick += async (s, e) => await RefreshProductsFromApiAsync().ConfigureAwait(true);
            _productSyncTimer.Start();
        }
        private async Task RefreshProductsFromApiAsync()
        {
            if (_productSyncInProgress) return;
            _productSyncInProgress = true;
            try
            {
                await LoadProductsFromD365Async().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("RefreshProductsFromApiAsync: " + ex.Message);
            }
            finally
            {
                _productSyncInProgress = false;
            }
        }
        private async Task SyncOfflineStockUpdatesAsync()
        {
            if (!GetOnline()) return;

            var pending = new List<(long PkId, int ItemId, decimal Qty)>();
            await Task.Run(() =>
            {
                EnsureOfflineSyncSchema();
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            SELECT PKId, ItemID, SaleQty
            FROM PendingStockUpdates
            WHERE CompanyID = @cid AND Synced = 0
            ORDER BY PKId;";
                cmd.Parameters.AddWithValue("@cid", _companyId);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                    pending.Add((rdr.GetInt64(0), rdr.GetInt32(1), Convert.ToDecimal(rdr.GetDouble(2))));
            }).ConfigureAwait(false);

            if (pending.Count == 0) return;

            int synced = 0, failed = 0;
            foreach (var row in pending)
            {
                try
                {// in SyncOfflineStockUpdatesAsync — use the same refKey when re-queuing/re-sending
                    string refKey = $"{row.PkId}-{row.ItemId}"; // or better: store InvoiceNo alongside the queue row
                    bool ok = await ProcessSaleStockAsync(row.ItemId, _companyId, row.Qty, refKey).ConfigureAwait(true);
                    if (ok)
                    {
                        await MarkOfflineStockSyncedAsync(row.PkId).ConfigureAwait(true);
                        synced++;
                    }
                    else
                    {
                        await MarkOfflineStockAttemptFailedAsync(row.PkId, "API returned failure").ConfigureAwait(true);
                        failed++;
                        if (!GetOnline()) break;
                    }
                }
                catch (Exception ex)
                {
                    await MarkOfflineStockAttemptFailedAsync(row.PkId, ex.Message).ConfigureAwait(true);
                    failed++;
                    if (!GetOnline()) break;
                }
            }

            if (synced > 0 || failed > 0)
                Debug.WriteLine($"SyncOfflineStockUpdatesAsync: {synced} synced, {failed} still pending.");
        }

        private async Task SyncOfflineSOInvoicesAsync()
        {
            if (!GetOnline()) return;

            var pending = new List<(long PkId, string SONumber)>();
            await Task.Run(() =>
            {
                EnsureOfflineSyncSchema();
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            SELECT PKId, SONumber
            FROM PendingSOInvoices
            WHERE CompanyID = @cid AND Synced = 0
            ORDER BY PKId;";
                cmd.Parameters.AddWithValue("@cid", _companyId);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                    pending.Add((rdr.GetInt64(0), rdr.GetString(1)));
            }).ConfigureAwait(false);

            if (pending.Count == 0) return;

            int synced = 0, failed = 0;
            foreach (var row in pending)
            {
                try
                {
                    var so = await SalesOrderApi.GetSalesOrderBySoNumberAsync(row.SONumber).ConfigureAwait(true);
                    if (so == null)
                    {
                        // SO itself may not have synced yet (e.g. still in PendingSalesOrders) — try again next tick.
                        await MarkOfflineSOInvoiceAttemptFailedAsync(row.PkId, "SO not found yet").ConfigureAwait(true);
                        failed++;
                        continue;
                    }

                    bool ok = (await CreateAndConfirmSOInvoiceAsync(so).ConfigureAwait(true)).Success;
                    if (ok)
                    {
                        await MarkOfflineSOInvoiceSyncedAsync(row.PkId).ConfigureAwait(true);
                        synced++;
                    }
                    else
                    {
                        await MarkOfflineSOInvoiceAttemptFailedAsync(row.PkId, "Invoice creation/confirm failed").ConfigureAwait(true);
                        failed++;
                        if (!GetOnline()) break;
                    }
                }
                catch (Exception ex)
                {
                    await MarkOfflineSOInvoiceAttemptFailedAsync(row.PkId, ex.Message).ConfigureAwait(true);
                    failed++;
                    if (!GetOnline()) break;
                }
            }

            if (synced > 0)
                ShowStatus($"✓ Auto-synced {synced} pending SO Invoice(s).", true);
            if (synced > 0 || failed > 0)
                Debug.WriteLine($"SyncOfflineSOInvoicesAsync: {synced} synced, {failed} still pending.");
        }

        private async Task SyncOfflineCustomerPaymentsAsync()
        {
            if (!GetOnline()) return;

            var pending = new List<(long PkId, string SONumber, string Json, int? PaymentId, int ModifiedBy, int? BankAccountId)>();

            await Task.Run(() =>
            {
                EnsureOfflineSyncSchema();
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            SELECT PKId, SONumber, PayloadJson, PaymentId, ModifiedBy, BankAccountId
            FROM PendingCustomerPayments
            WHERE CompanyID = @cid AND Synced = 0
            ORDER BY PKId;";
                cmd.Parameters.AddWithValue("@cid", _companyId);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    pending.Add((
                        rdr.GetInt64(0),
                        rdr.GetString(1),
                        rdr.GetString(2),
                        rdr.IsDBNull(3) ? (int?)null : rdr.GetInt32(3),
                        rdr.GetInt32(4),
                        rdr.IsDBNull(5) ? (int?)null : rdr.GetInt32(5)
                    ));
                }
            }).ConfigureAwait(false);

            if (pending.Count == 0) return;

            int synced = 0, failed = 0;

            foreach (var row in pending)
            {
                try
                {
                    int? paymentId = row.PaymentId;

                    // ── Phase 1: Save (only if not already saved by a previous partial attempt) ──
                    if (!paymentId.HasValue || paymentId.Value <= 0)
                    {
                        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        var payload = JsonSerializer.Deserialize<SalesOrderApi.SaveCustomerPaymentPayload>(row.Json, opts);
                        if (payload == null)
                        {
                            await MarkOfflineCustomerPaymentAttemptFailedAsync(row.PkId, "Payload deserialize failed").ConfigureAwait(true);
                            failed++;
                            continue;
                        }

                        var saveResult = await SalesOrderApi.SaveCustomerPaymentAsync(payload).ConfigureAwait(true);
                        if (!saveResult.Success || !saveResult.PaymentId.HasValue)
                        {
                            await MarkOfflineCustomerPaymentAttemptFailedAsync(row.PkId, "Save failed").ConfigureAwait(true);
                            failed++;
                            if (!GetOnline()) break;
                            continue;
                        }

                        paymentId = saveResult.PaymentId.Value;
                        await MarkOfflineCustomerPaymentPaymentIdAsync(row.PkId, paymentId.Value).ConfigureAwait(true);
                    }

                    // ── Phase 2: Post ──
                    bool posted = await SalesOrderApi.PostCustomerPaymentAsync(
                        paymentId.Value, row.ModifiedBy, row.BankAccountId).ConfigureAwait(true);

                    if (posted)
                    {
                        await MarkOfflineCustomerPaymentSyncedAsync(row.PkId).ConfigureAwait(true);
                        synced++;
                    }
                    else
                    {
                        await MarkOfflineCustomerPaymentAttemptFailedAsync(row.PkId, "Post failed").ConfigureAwait(true);
                        failed++;
                        if (!GetOnline()) break;
                    }
                }
                catch (Exception ex)
                {
                    await MarkOfflineCustomerPaymentAttemptFailedAsync(row.PkId, ex.Message).ConfigureAwait(true);
                    failed++;
                    if (!GetOnline()) break;
                }
            }

            if (synced > 0)
                ShowStatus($"✓ Auto-synced {synced} pending cash payment(s).", true);
            if (synced > 0 || failed > 0)
                Debug.WriteLine($"SyncOfflineCustomerPaymentsAsync: {synced} synced, {failed} still pending.");
        }

        private async Task<bool> QueueOfflineSalesOrderAsync(string invoiceNo, CreateSalesOrderPayload payload)
        {
            try
            {
                string json = JsonSerializer.Serialize(payload);

                // capture UI state before leaving the UI thread
                decimal cash = _isCreditSale ? 0m : _splitCash;
                decimal bank = _isCreditSale ? 0m : _splitUpi;
                decimal card = _isCreditSale ? 0m : _splitCard;
                int? bankId = _selectedBankAccount?.BankAccountID;
                string bankNo = _selectedBankAccount?.AccountNumber ?? "";
                int createdBy = CurrentUser.UserInfo?.UserID ?? 0;
                decimal grand = GrandTotal();
                int customerId = payload.CustomerId;

                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                INSERT INTO PendingSalesOrders
                  (CompanyID, InvoiceNo, PayloadJson, CreatedUtc, Synced, Stage,
                   CashAmt, BankAmt, CardAmt, BankAccountId, BankAccountNo, CustomerId, GrandTotal, CreatedBy)
                VALUES
                  (@cid, @inv, @json, @created, 0, 0,
                   @cash, @bank, @card, @bankId, @bankNo, @cust, @grand, @by);";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    cmd.Parameters.AddWithValue("@inv", invoiceNo);
                    cmd.Parameters.AddWithValue("@json", json);
                    cmd.Parameters.AddWithValue("@created", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@cash", (double)cash);
                    cmd.Parameters.AddWithValue("@bank", (double)bank);
                    cmd.Parameters.AddWithValue("@card", (double)card);
                    cmd.Parameters.AddWithValue("@bankId", (object)bankId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@bankNo", bankNo);
                    cmd.Parameters.AddWithValue("@cust", customerId);
                    cmd.Parameters.AddWithValue("@grand", (double)grand);
                    cmd.Parameters.AddWithValue("@by", createdBy);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);

                return true;
            }
            catch (Exception ex) { Debug.WriteLine("QueueOfflineSalesOrderAsync: " + ex.Message); return false; }
        }
        private async Task<bool> QueueOfflineStockUpdateAsync(int itemId, int companyId, decimal saleQty)
        {
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                INSERT INTO PendingStockUpdates (CompanyID, ItemID, SaleQty, CreatedUtc, Synced)
                VALUES (@cid, @item, @qty, @created, 0);";
                    cmd.Parameters.AddWithValue("@cid", companyId);
                    cmd.Parameters.AddWithValue("@item", itemId);
                    cmd.Parameters.AddWithValue("@qty", (double)saleQty);
                    cmd.Parameters.AddWithValue("@created", DateTime.UtcNow.ToString("o"));
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);

                Debug.WriteLine($"QueueOfflineStockUpdateAsync: queued item {itemId} qty {saleQty} for later sync.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("QueueOfflineStockUpdateAsync: " + ex.Message);
                return false;
            }
        }

        private async Task<bool> QueueOfflineSOInvoiceAsync(int companyId, string soNumber)
        {
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                INSERT INTO PendingSOInvoices (CompanyID, SONumber, CreatedUtc, Synced)
                VALUES (@cid, @so, @created, 0);";
                    cmd.Parameters.AddWithValue("@cid", companyId);
                    cmd.Parameters.AddWithValue("@so", soNumber);
                    cmd.Parameters.AddWithValue("@created", DateTime.UtcNow.ToString("o"));
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);

                Debug.WriteLine($"QueueOfflineSOInvoiceAsync: queued SO {soNumber} for later invoicing.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("QueueOfflineSOInvoiceAsync: " + ex.Message);
                return false;
            }
        }

        private async Task MarkOfflineStockSyncedAsync(long pkId)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingStockUpdates SET Synced = 1, LastAttemptUtc = @t WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineStockSyncedAsync: " + ex.Message); }
        }

        private async Task MarkOfflineStockAttemptFailedAsync(long pkId, string error)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingStockUpdates SET LastAttemptUtc = @t, LastError = @err WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@err", error ?? "");
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineStockAttemptFailedAsync: " + ex.Message); }
        }

        private async Task<bool> QueueOfflineCustomerPaymentAsync(
    int companyId, string soNumber, SalesOrderApi.SaveCustomerPaymentPayload payload,
    int modifiedBy, int? bankAccountId)
        {
            try
            {
                string json = JsonSerializer.Serialize(payload);

                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                INSERT INTO PendingCustomerPayments
                    (CompanyID, SONumber, PayloadJson, PaymentId, ModifiedBy, BankAccountId, CreatedUtc, Synced)
                VALUES
                    (@cid, @so, @json, NULL, @modBy, @bank, @created, 0);";
                    cmd.Parameters.AddWithValue("@cid", companyId);
                    cmd.Parameters.AddWithValue("@so", soNumber ?? "");
                    cmd.Parameters.AddWithValue("@json", json);
                    cmd.Parameters.AddWithValue("@modBy", modifiedBy);
                    cmd.Parameters.AddWithValue("@bank", (object)bankAccountId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@created", DateTime.UtcNow.ToString("o"));
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);

                Debug.WriteLine($"QueueOfflineCustomerPaymentAsync: queued cash payment for SO {soNumber}.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("QueueOfflineCustomerPaymentAsync: " + ex.Message);
                return false;
            }
        }

        private async Task MarkOfflineCustomerPaymentPaymentIdAsync(long pkId, int paymentId)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingCustomerPayments SET PaymentId = @pid WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@pid", paymentId);
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineCustomerPaymentPaymentIdAsync: " + ex.Message); }
        }

        private async Task MarkOfflineCustomerPaymentSyncedAsync(long pkId)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingCustomerPayments SET Synced = 1, LastAttemptUtc = @t WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineCustomerPaymentSyncedAsync: " + ex.Message); }
        }

        private async Task MarkOfflineCustomerPaymentAttemptFailedAsync(long pkId, string error)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingCustomerPayments SET LastAttemptUtc = @t, LastError = @err WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@err", error ?? "");
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineCustomerPaymentAttemptFailedAsync: " + ex.Message); }
        }

        private async Task MarkOfflineSOInvoiceSyncedAsync(long pkId)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingSOInvoices SET Synced = 1, LastAttemptUtc = @t WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineSOInvoiceSyncedAsync: " + ex.Message); }
        }

        private async Task MarkOfflineSOInvoiceAttemptFailedAsync(long pkId, string error)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingSOInvoices SET LastAttemptUtc = @t, LastError = @err WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@err", error ?? "");
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineSOInvoiceAttemptFailedAsync: " + ex.Message); }
        }
        //private void StartOfflineOrderSyncTimer()
        //{
        //    if (_offlineOrderSyncTimer != null) return; // already running

        //    _offlineOrderSyncTimer = new System.Windows.Forms.Timer { Interval = OFFLINE_ORDER_SYNC_INTERVAL_MS };
        //    _offlineOrderSyncTimer.Tick += async (s, e) => await SyncAllOfflineDataAsync().ConfigureAwait(true);
        //    _offlineOrderSyncTimer.Start();

        //    // Also try once shortly after startup, in case items were queued
        //    // in a previous offline session.
        //    _ = SyncAllOfflineDataAsync();
        //}

        // ── Runs every offline queue in dependency order: Sales Orders first
        //    (so newly-created SOs exist before we try to invoice them), then
        //    SO Invoices, then any stock updates that still need pushing. ──
        private async Task SyncAllOfflineDataAsync()
        {
            if (_offlineSyncInProgress) return;
            if (!GetOnline()) return;

            _offlineSyncInProgress = true;
            try
            {
                await SyncOfflineSalesOrdersInnerAsync().ConfigureAwait(true);
                await SyncOfflineCustomerPaymentsAsync().ConfigureAwait(true);
                await SyncOfflineSOInvoicesAsync().ConfigureAwait(true);
                await SyncOfflineStockUpdatesAsync().ConfigureAwait(true);
            }
            finally
            {
                _offlineSyncInProgress = false;
            }
        }
        private class OfflineSaleRow
        {
            public long PkId; public string InvoiceNo, Json, SoNumber, BankAccountNo;
            public int Stage, CustomerId, CreatedBy;
            public int? InvoiceId, PaymentId, BankAccountId;
            public decimal Cash, Bank, Card, Grand;
        }

        private List<OfflineSaleRow> LoadPendingOfflineSales()
        {
            var list = new List<OfflineSaleRow>();
            EnsureOfflineSyncSchema();
            using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
        SELECT PKId, InvoiceNo, PayloadJson, Stage, SONumber, InvoiceId, PaymentId,
               CashAmt, BankAmt, CardAmt, BankAccountId, BankAccountNo, CustomerId, GrandTotal, CreatedBy
        FROM PendingSalesOrders WHERE CompanyID = @cid AND Synced = 0 ORDER BY PKId;";
            cmd.Parameters.AddWithValue("@cid", _companyId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new OfflineSaleRow
                {
                    PkId = r.GetInt64(0),
                    InvoiceNo = r.GetString(1),
                    Json = r.GetString(2),
                    Stage = r.IsDBNull(3) ? 0 : r.GetInt32(3),
                    SoNumber = r.IsDBNull(4) ? null : r.GetString(4),
                    InvoiceId = r.IsDBNull(5) ? (int?)null : r.GetInt32(5),
                    PaymentId = r.IsDBNull(6) ? (int?)null : r.GetInt32(6),
                    Cash = r.IsDBNull(7) ? 0m : Convert.ToDecimal(r.GetDouble(7)),
                    Bank = r.IsDBNull(8) ? 0m : Convert.ToDecimal(r.GetDouble(8)),
                    Card = r.IsDBNull(9) ? 0m : Convert.ToDecimal(r.GetDouble(9)),
                    BankAccountId = r.IsDBNull(10) ? (int?)null : r.GetInt32(10),
                    BankAccountNo = r.IsDBNull(11) ? "" : r.GetString(11),
                    CustomerId = r.IsDBNull(12) ? 0 : r.GetInt32(12),
                    Grand = r.IsDBNull(13) ? 0m : Convert.ToDecimal(r.GetDouble(13)),
                    CreatedBy = r.IsDBNull(14) ? 0 : r.GetInt32(14)
                });
            return list;
        }

        private async Task SaveOfflineSaleStageAsync(long pk, int stage, string soNumber, int? invoiceId, int? paymentId)
        {
            await Task.Run(() =>
            {
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            UPDATE PendingSalesOrders
            SET Stage=@s, SONumber=COALESCE(@so,SONumber), InvoiceId=COALESCE(@inv,InvoiceId),
                PaymentId=COALESCE(@pay,PaymentId), LastAttemptUtc=@t
            WHERE PKId=@id;";
                cmd.Parameters.AddWithValue("@s", stage);
                cmd.Parameters.AddWithValue("@so", (object)soNumber ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@inv", (object)invoiceId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@pay", (object)paymentId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                cmd.Parameters.AddWithValue("@id", pk);
                cmd.ExecuteNonQuery();
            }).ConfigureAwait(false);
        }

        private async Task SyncOfflineSalesOrdersInnerAsync()
        {
            if (!GetOnline()) return;

            var pending = await Task.Run(LoadPendingOfflineSales).ConfigureAwait(true);
            if (pending.Count == 0) return;

            int synced = 0, failed = 0;
            foreach (var row in pending)
            {
                try
                {
                    if (await SyncOneOfflineSaleAsync(row).ConfigureAwait(true)) synced++;
                    else { failed++; if (!GetOnline()) break; }
                }
                catch (Exception ex)
                {
                    await MarkOfflineOrderAttemptFailedAsync(row.PkId, ex.Message).ConfigureAwait(true);
                    failed++;
                    if (!GetOnline()) break;
                }
            }

            Debug.WriteLine($"SyncOfflineSales: {synced} synced, {failed} pending.");
            if (synced > 0)
            {
                ShowStatus($"✓ Offline sync: {synced} sale(s) pushed to server.", true);
                _ = LoadStockCacheAsync();
                DashboardEventBus.Notify();
            }
        }

        // ── Reduces server stock for a queued offline sale using the saved payload lines.
        //    Lines are already in base units. RequestRef is the same format as the online
        //    path ("{invoiceNo}-{itemId}"), so a retry won't double-reduce if the server
        //    honours RequestRef. ──
        private async Task<bool> ReduceStockForOfflineSaleAsync(OfflineSaleRow row)
        {
            var payload = JsonSerializer.Deserialize<CreateSalesOrderPayload>(
                row.Json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (payload?.Lines == null) return true;

            foreach (var g in payload.Lines
                         .Where(l => l.ItemId > 0 && l.Qty > 0)
                         .GroupBy(l => l.ItemId))
            {
                string refKey = $"{row.InvoiceNo}-{g.Key}";
                bool ok = await ProcessSaleStockAsync(g.Key, _companyId, g.Sum(x => x.Qty), refKey)
                                    .ConfigureAwait(true);
                if (!ok) return false;
            }
            return true;
        }

        private async Task<bool> SyncOneOfflineSaleAsync(OfflineSaleRow row)
        {
            string soNumber = row.SoNumber;

            // ── Stage 0 → create Sales Order ──
            if (row.Stage < 1)
            {
                var payload = JsonSerializer.Deserialize<CreateSalesOrderPayload>(
                    row.Json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (payload == null) { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Bad payload"); return false; }

                var r = await SalesOrderApi.CreateSalesOrderAsync(payload).ConfigureAwait(true);
                if (!r.Success) { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Create SO failed"); return false; }

                soNumber = r.SoNumber;
                row.Stage = 1;
                await SaveOfflineSaleStageAsync(row.PkId, 1, soNumber, null, null).ConfigureAwait(true);
            }

            if (string.IsNullOrWhiteSpace(soNumber))
            {
                // SO exists on server but number couldn't be read — can't invoice automatically.
                // Still reduce stock so the server inventory is correct.
                if (row.Stage < 4)
                {
                    if (!await ReduceStockForOfflineSaleAsync(row).ConfigureAwait(true))
                    {
                        await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Stock reduce failed");
                        return false;
                    }
                    row.Stage = 4;
                    await SaveOfflineSaleStageAsync(row.PkId, 4, null, row.InvoiceId, row.PaymentId).ConfigureAwait(true);
                }

                await MarkOfflineOrderAttemptFailedAsync(row.PkId, "SO created but SO number unknown — invoice manually");
                await MarkOfflineOrderSyncedAsync(row.PkId);
                return true;
            }

            // ── Stage 1 → create + confirm SO Invoice ──
            if (row.Stage < 2)
            {
                int? invId = row.InvoiceId;
                if (invId.HasValue && invId.Value > 0)
                {
                    if (!await SalesOrderApi.ConfirmSOInvoiceAsync(invId.Value).ConfigureAwait(true))
                    { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Invoice confirm failed"); return false; }
                }
                else
                {
                    var so = await SalesOrderApi.GetSalesOrderBySoNumberAsync(soNumber).ConfigureAwait(true);
                    if (so == null) { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "SO not found yet"); return false; }

                    var inv = await CreateAndConfirmSOInvoiceAsync(so).ConfigureAwait(true);
                    if (inv.InvoiceId.HasValue && inv.InvoiceId.Value > 0)
                        await SaveOfflineSaleStageAsync(row.PkId, 1, soNumber, inv.InvoiceId, null).ConfigureAwait(true);
                    if (!inv.Success) { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Invoice create/confirm failed"); return false; }
                    invId = inv.InvoiceId;
                }
                row.InvoiceId = invId;
                row.Stage = 2;
                await SaveOfflineSaleStageAsync(row.PkId, 2, soNumber, invId, null).ConfigureAwait(true);
            }

            // ── Stage 2 → customer payment (cash + bank; credit sales have none) ──
            if (row.Stage < 3)
            {
                decimal settle = Math.Min(row.Cash + row.Bank, row.Grand);
                if (settle > 0.001m)
                {
                    int? paymentId = row.PaymentId;
                    int? bankId = row.Bank > 0 ? row.BankAccountId : null;

                    if (!paymentId.HasValue || paymentId.Value <= 0)
                    {
                        var save = new SalesOrderApi.SaveCustomerPaymentPayload
                        {
                            CompanyId = _companyId,
                            CustomerId = row.CustomerId,
                            PaymentDate = DateTime.Now,
                            PaymentMethod = row.Bank > 0 ? "Bank Transfer" : "Cash",
                            BankAccountId = bankId ?? 0,
                            ReferenceNo = row.Bank > 0 ? row.BankAccountNo : "",
                            CurrencyCode = _currencySymbol,
                            ExchangeRate = 1m,
                            Description = "POS Sale",
                            Comments = $"Auto-settled from offline POS sale {row.InvoiceNo} ({soNumber})",
                            PaymentStatus = "Draft",
                            CreatedBy = row.CreatedBy,
                            Settlements = new List<SalesOrderApi.CustomerPaymentSettlementDto>
                    {
                        new SalesOrderApi.CustomerPaymentSettlementDto
                        {
                            InvoiceID = row.InvoiceId ?? 0, InvoiceNo = soNumber,
                            InvoiceAmount = row.Grand, AmountToSettle = settle
                        }
                    }
                        };
                        var res = await SalesOrderApi.SaveCustomerPaymentAsync(save).ConfigureAwait(true);
                        if (!res.Success || !res.PaymentId.HasValue)
                        { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Payment save failed"); return false; }

                        paymentId = res.PaymentId;
                        row.PaymentId = paymentId;
                        await SaveOfflineSaleStageAsync(row.PkId, 2, soNumber, row.InvoiceId, paymentId).ConfigureAwait(true);
                    }

                    if (!await SalesOrderApi.PostCustomerPaymentAsync(paymentId.Value, row.CreatedBy, bankId).ConfigureAwait(true))
                    { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Payment post failed"); return false; }
                }

                row.Stage = 3;
                await SaveOfflineSaleStageAsync(row.PkId, 3, soNumber, row.InvoiceId, row.PaymentId).ConfigureAwait(true);
            }

            // ── Stage 3 → reduce server stock (this was missing for offline sales) ──
            if (row.Stage < 4)
            {
                if (!await ReduceStockForOfflineSaleAsync(row).ConfigureAwait(true))
                { await MarkOfflineOrderAttemptFailedAsync(row.PkId, "Stock reduce failed"); return false; }

                row.Stage = 4;
                await SaveOfflineSaleStageAsync(row.PkId, 4, soNumber, row.InvoiceId, row.PaymentId).ConfigureAwait(true);
            }

            await MarkOfflineOrderSyncedAsync(row.PkId).ConfigureAwait(true);
            return true;
        }
        private async Task MarkOfflineOrderSyncedAsync(long pkId)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingSalesOrders SET Synced = 1, LastAttemptUtc = @t WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineOrderSyncedAsync: " + ex.Message); }
        }

        private async Task MarkOfflineOrderAttemptFailedAsync(long pkId, string error)
        {
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE PendingSalesOrders SET LastAttemptUtc = @t, LastError = @err WHERE PKId = @id;";
                    cmd.Parameters.AddWithValue("@t", DateTime.UtcNow.ToString("o"));
                    cmd.Parameters.AddWithValue("@err", error ?? "");
                    cmd.Parameters.AddWithValue("@id", pkId);
                    cmd.ExecuteNonQuery();
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("MarkOfflineOrderAttemptFailedAsync: " + ex.Message); }
        }
        private async Task LoadCustomersAsync()
        {
            List<CustomerFullDto> list = null;

            try
            {
                if (GetOnline())
                {
                    using var http = new System.Net.Http.HttpClient();
                    http.Timeout = TimeSpan.FromSeconds(15);
                    var resp = await http.GetAsync($"{ApiBaseUrl}/api/customers").ConfigureAwait(false);

                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        var result = JsonSerializer.Deserialize<CustomerListDto>(json, opts);

                        list = (result?.Data ?? new List<CustomerFullDto>())
                            .Where(c => c.Status)
                            .OrderBy(c => c.CustomerName)
                            .ToList();

                        if (list.Count > 0)
                            await SaveCustomersToLocalCacheAsync(list).ConfigureAwait(true);
                    }
                    else
                    {
                        ShowStatus($"Customer API error {(int)resp.StatusCode} — using local cache.", false);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadCustomersAsync (API): " + ex.Message);
            }

            if (list == null || list.Count == 0)
            {
                list = await LoadCustomersFromLocalCacheAsync().ConfigureAwait(true);
                if (list.Count == 0)
                {
                    ShowStatus("No customers available (offline, no cache).", false);
                    return;
                }
                ShowStatus($"📴 Offline — loaded {list.Count} customers from cache.", true);
            }

            this.BeginInvoke(new Action(() =>
            {
                _customersList = list;
                _cmbCustomer.Items.Clear();
                foreach (var c in list) _cmbCustomer.Items.Add(c);

                var defaultCustomer = list.FirstOrDefault(c =>
                        c.CustomerCode.Equals(DEFAULT_CUSTOMER_CODE, StringComparison.OrdinalIgnoreCase))
                    ?? list.FirstOrDefault(c =>
                        c.CustomerName.Equals("Walk-in", StringComparison.OrdinalIgnoreCase))
                    ?? list.FirstOrDefault();

                if (defaultCustomer != null)
                {
                    _cmbCustomer.SelectedItem = defaultCustomer;
                    _selectedCustomer = defaultCustomer;
                    _customerNameValue = defaultCustomer.CustomerName;
                    _customerAddressValue = defaultCustomer.Address;
                }

                if (list == _customersList)
                    ShowStatus($"✓ Loaded {list.Count} customers.", true);
            }));
        }

        private void CmbCustomer_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_cmbCustomer.SelectedItem is not CustomerFullDto c) return;

            _selectedCustomer = c;
            _customerNameValue = c.CustomerName;
            _customerAddressValue = c.Address;

            SelectPaymentTermById(c.PaymentTermID);

            ShowStatus($"👤 Customer: {c.CustomerName}", true);
        }
        private void ShowReprintHistory()
        {
            var frm = new ReprintHistoryForm(
                _companyId,
                _currencySymbol,
                _companyName,
                _companyAddress,
                _companyPhone,
                _companyVat,
                _companyWebsite,
                _salesOfficeInfo,
                this);
            frm.ShowDialog(this);
        }











        
         
        private async Task LoadStockCacheAsync()
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(30);

                var resp = await http.GetAsync($"{ApiBaseUrl}/api/stock?companyId={_companyId}").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    Debug.WriteLine($"LoadStockCacheAsync: API returned {(int)resp.StatusCode}");
                    await LoadStockCacheFromLocalAsync().ConfigureAwait(false); // fall back to last-known snapshot
                    return;
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);

                JsonElement arr = root;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var dataEl))
                    arr = dataEl;

                if (arr.ValueKind != JsonValueKind.Array)
                {
                    await LoadStockCacheFromLocalAsync().ConfigureAwait(false);
                    return;
                }

                var newCache = new Dictionary<string, (decimal, decimal)>(StringComparer.OrdinalIgnoreCase);

                foreach (var row in arr.EnumerateArray())
                {
                    string itemId = GetStrProp(row, "itemID", "ItemID", "itemId", "ItemId");
                    if (string.IsNullOrWhiteSpace(itemId)) continue;

                    decimal onHand = GetDecProp(row, "onHandQty", "OnHandQty", "onHand", "OnHand");
                    decimal reserved = GetDecProp(row, "reservedQty", "ReservedQty", "reserved", "Reserved");

                    newCache[itemId] = (onHand, reserved);
                }

                _stockCache = newCache;
                _stockCacheLoaded = true;
                Debug.WriteLine($"LoadStockCacheAsync: {newCache.Count} stock rows cached (in-memory).");

                await SaveStockCacheToLocalAsync(newCache).ConfigureAwait(false);

                // NEW — keep quick-add in sync with live stock
                if (this.IsHandleCreated && !this.IsDisposed)
                    this.BeginInvoke(new Action(BuildHotItems));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadStockCacheAsync: " + ex.Message);
                // API unreachable — try to at least populate from the last known snapshot.
                await LoadStockCacheFromLocalAsync().ConfigureAwait(false);
            }
        }

        // ── Writes the freshly-fetched cache into StoreStockCache (full refresh for this company). ──
        private async Task SaveStockCacheToLocalAsync(Dictionary<string, (decimal onHand, decimal reserved)> cache)
        {
            if (cache == null || cache.Count == 0) return;
            try
            {
                await Task.Run(() =>
                {
                    EnsureOfflineSyncSchema();
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var tx = conn.BeginTransaction();

                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM StoreStockCache WHERE CompanyID = @cid;";
                        del.Parameters.AddWithValue("@cid", _companyId);
                        del.ExecuteNonQuery();
                    }

                    string nowUtc = DateTime.UtcNow.ToString("o");
                    foreach (var kvp in cache)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = @"
                    INSERT INTO StoreStockCache (CompanyID, ItemID, OnHandQty, ReservedQty, LastSyncUtc)
                    VALUES (@cid, @item, @onhand, @res, @sync)
                    ON CONFLICT(CompanyID, ItemID) DO UPDATE SET
                        OnHandQty   = excluded.OnHandQty,
                        ReservedQty = excluded.ReservedQty,
                        LastSyncUtc = excluded.LastSyncUtc;";
                        ins.Parameters.AddWithValue("@cid", _companyId);
                        ins.Parameters.AddWithValue("@item", kvp.Key);
                        ins.Parameters.AddWithValue("@onhand", (double)kvp.Value.Item1);
                        ins.Parameters.AddWithValue("@res", (double)kvp.Value.Item2);
                        ins.Parameters.AddWithValue("@sync", nowUtc);
                        ins.ExecuteNonQuery();
                    }

                    tx.Commit();
                    Debug.WriteLine($"SaveStockCacheToLocalAsync: persisted {cache.Count} stock rows.");
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveStockCacheToLocalAsync: " + ex.Message);
            }
        }

        // ── Loads the last-known snapshot from SQLite into _stockCache — used at
        //    startup-while-offline, or whenever a live API refresh fails. ──
        private async Task LoadStockCacheFromLocalAsync()
        {
            try
            {
                EnsureOfflineSyncSchema();
                var loaded = new Dictionary<string, (decimal, decimal)>(StringComparer.OrdinalIgnoreCase);

                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                SELECT ItemID, OnHandQty, ReservedQty
                FROM StoreStockCache
                WHERE CompanyID = @cid;";
                    cmd.Parameters.AddWithValue("@cid", _companyId);
                    using var rdr = cmd.ExecuteReader();
                    while (rdr.Read())
                    {
                        string itemId = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                        if (string.IsNullOrWhiteSpace(itemId)) continue;
                        decimal onHand = rdr.IsDBNull(1) ? 0m : Convert.ToDecimal(rdr.GetDouble(1));
                        decimal reserved = rdr.IsDBNull(2) ? 0m : Convert.ToDecimal(rdr.GetDouble(2));
                        loaded[itemId] = (onHand, reserved);
                    }
                }).ConfigureAwait(false);

                if (loaded.Count > 0)
                {
                    // Only overwrite in-memory cache if we don't already have a fresher one.
                    if (_stockCache == null || _stockCache.Count == 0)
                    {
                        _stockCache = loaded;
                        _stockCacheLoaded = true;
                    }
                    Debug.WriteLine($"LoadStockCacheFromLocalAsync: {loaded.Count} stock rows loaded from local snapshot.");
                }
                else
                {
                    Debug.WriteLine("LoadStockCacheFromLocalAsync: no local stock snapshot found.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadStockCacheFromLocalAsync: " + ex.Message);
            }
        }

        private static string GetStrProp(JsonElement el, params string[] names)
        {
            foreach (var prop in el.EnumerateObject())
            {
                foreach (var n in names)
                {
                    if (string.Equals(prop.Name, n, StringComparison.OrdinalIgnoreCase))
                        return prop.Value.ValueKind == JsonValueKind.Number
                            ? prop.Value.GetRawText()
                            : prop.Value.GetString() ?? "";
                }
            }
            return "";
        }

        private static decimal GetDecProp(JsonElement el, params string[] names)
        {
            foreach (var prop in el.EnumerateObject())
            {
                foreach (var n in names)
                {
                    if (string.Equals(prop.Name, n, StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number)
                            return prop.Value.GetDecimal();
                        // Tolerate stock values sent back as strings, e.g. "25.00"
                        if (prop.Value.ValueKind == JsonValueKind.String
                            && decimal.TryParse(prop.Value.GetString(), out decimal parsed))
                            return parsed;
                    }
                }
            }
            return 0m;
        }
        private async Task<(decimal onHand, decimal reserved)> GetLiveStoreStockAsync(string barcode)
        {
            if (string.IsNullOrWhiteSpace(barcode)) return (0m, 0m);
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(15);

                var resp = await http.GetAsync($"{ApiBaseUrl}/api/stock/item?itemId={Uri.EscapeDataString(barcode)}&companyId={_companyId}")
                    .ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode) return (0m, 0m);

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);

                JsonElement obj = root;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var dataEl))
                    obj = dataEl;

                if (obj.ValueKind == JsonValueKind.Array && obj.GetArrayLength() > 0)
                    obj = obj[0];

                decimal onHand = GetDecProp(obj, "onHandQty", "OnHandQty", "onHand", "OnHand");
                decimal reserved = GetDecProp(obj, "reservedQty", "ReservedQty", "reserved", "Reserved");

                // Keep the bulk cache in sync too
                _stockCache[barcode] = (onHand, reserved);

                return (onHand, reserved);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetLiveStoreStockAsync: " + ex.Message);
                return (0m, 0m);
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  STOCK AVAILABILITY CHECK
        //  Returns the qty still available to sell for this barcode, accounting
        //  for on-hand minus already-reserved (server-side) minus what's already
        //  sitting in the current cart for the same item (excluding the line
        //  being checked, if any).
        // ── Fast, cache-based lookup — used for UI display (tooltips, search rows) ──
        // ── Cache-based lookup — used for UI display (tooltips, search rows) ──
        private (decimal onHand, decimal reserved) GetStoreStock(int itemId)
        {
            if (itemId <= 0) return (0m, 0m);
            if (_stockCache.TryGetValue(itemId.ToString(), out var v)) return v;
            return (0m, 0m);
        }


        // ── Live, authoritative single-item check  (GET /api/stock/item?itemId=X&companyId=Y) ──
        private async Task<(decimal onHand, decimal reserved, bool found)> GetLiveStoreStockAsync(int itemId)
        {
            if (itemId <= 0) return (0m, 0m, false);
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(15);

                var resp = await http.GetAsync($"{ApiBaseUrl}/api/stock/item?itemId={itemId}&companyId={_companyId}")
                    .ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    Debug.WriteLine($"GetLiveStoreStockAsync: API returned {(int)resp.StatusCode} for item {itemId}");
                    return (0m, 0m, false);
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement root = JsonSerializer.Deserialize<JsonElement>(json);

                JsonElement obj = root;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var dataEl))
                    obj = dataEl;

                if (obj.ValueKind == JsonValueKind.Array)
                {
                    if (obj.GetArrayLength() == 0) return (0m, 0m, false);
                    obj = obj[0];
                }
                else if (obj.ValueKind == JsonValueKind.Null)
                {
                    return (0m, 0m, false);
                }

                decimal onHand = GetDecProp(obj, "onHandQty", "OnHandQty", "onHand", "OnHand");
                decimal reserved = GetDecProp(obj, "reservedQty", "ReservedQty", "reserved", "Reserved");

                _stockCache[itemId.ToString()] = (onHand, reserved);

                return (onHand, reserved, true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetLiveStoreStockAsync: " + ex.Message);
                return (0m, 0m, false);
            }
        }

        // ── Live, authoritative availability — used for actual enforcement ──
        private async Task<decimal> GetLiveAvailableStockAsync(int itemId, string excludeCartItemName = null, int? excludeUom = null)
        {
            if (itemId <= 0)
            {
                Debug.WriteLine($"GetLiveAvailableStockAsync: itemId not resolved for '{excludeCartItemName}' — treating as 0 available.");
                return 0m;
            }

            string barcode = _cart.FirstOrDefault(c => c.ItemId == itemId)?.Barcode
                           ?? _catalog.FirstOrDefault(p => p.ItemId == itemId)?.Barcode;

            decimal onHand, reserved;
            bool found;
            if (await Task.Run(() => GetOnline()).ConfigureAwait(true))
            {
                (onHand, reserved, found) = await GetLiveStoreStockAsync(itemId).ConfigureAwait(true);
                if (!found)
                    (onHand, reserved, found) = TryGetCachedStock(itemId, barcode);
            }
            else
            {
                (onHand, reserved, found) = TryGetCachedStock(itemId, barcode);
                if (found)
                    Debug.WriteLine($"GetLiveAvailableStockAsync: offline — using cached stock for item {itemId} ({onHand}/{reserved}).");
            }

            if (!found)
            {
                Debug.WriteLine($"GetLiveAvailableStockAsync: no stock record found (online or cached) for item {itemId} — treating as 0 available.");
                return 0m;
            }

            decimal remaining = Math.Max(0m, onHand - reserved);

            decimal alreadyInCart = _cart
                .Where(c => c.ItemId == itemId
                         && !(excludeCartItemName != null
                              && c.Name.Equals(excludeCartItemName, StringComparison.OrdinalIgnoreCase)
                              && (excludeUom == null || c.UOM == excludeUom.Value)))
                .Sum(c => c.Qty * GetUnitsPerPackForCartItem(c));

            decimal queuedOfflineQty = GetQueuedOfflineQtyForItem(itemId);

            return Math.Max(0m, remaining - alreadyInCart - queuedOfflineQty);
        }

        // ── Sums Qty for this ItemId across all not-yet-synced PendingSalesOrders payloads. ──
        private decimal GetQueuedOfflineQtyForItem(int itemId)
        {
            try
            {
                EnsureOfflineSyncSchema();
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            SELECT PayloadJson FROM PendingSalesOrders
            WHERE CompanyID = @cid AND Synced = 0;";
                cmd.Parameters.AddWithValue("@cid", _companyId);
                using var rdr = cmd.ExecuteReader();

                decimal total = 0m;
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

                while (rdr.Read())
                {
                    string json = rdr.IsDBNull(0) ? null : rdr.GetString(0);
                    if (string.IsNullOrWhiteSpace(json)) continue;

                    try
                    {
                        var payload = JsonSerializer.Deserialize<CreateSalesOrderPayload>(json, opts);
                        if (payload?.Lines == null) continue;
                        foreach (var line in payload.Lines)
                            if (line.ItemId == itemId)
                                total += line.Qty;   // already base units — don't multiply again  // ← same bug
                    }
                    catch { /* skip malformed rows */ }
                }

                return total;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetQueuedOfflineQtyForItem: " + ex.Message);
                return 0m;
            }
        }

        // ── Reads from the in-memory cache populated by LoadStockCacheAsync while online. ──
        private (decimal onHand, decimal reserved, bool found) TryGetCachedStock(int itemId, string barcode = null)
        {
            if (itemId <= 0 && string.IsNullOrWhiteSpace(barcode)) return (0m, 0m, false);

            // 1. In-memory cache first (fast path, populated by LoadStockCacheAsync this session)
            if (itemId > 0 && _stockCache.TryGetValue(itemId.ToString(), out var byId))
                return (byId.Item1, byId.Item2, true);

            if (!string.IsNullOrWhiteSpace(barcode))
            {
                if (_stockCache.TryGetValue(barcode, out var byBarcode))
                    return (byBarcode.Item1, byBarcode.Item2, true);

                string padded = barcode.PadLeft(13, '0');
                if (_stockCache.TryGetValue(padded, out var byPadded))
                    return (byPadded.Item1, byPadded.Item2, true);
            }

            // 2. In-memory missed — check the persisted SQLite snapshot
            //    (covers the case where the app just restarted offline and
            //    LoadStockCacheAsync's fire-and-forget call hasn't populated
            //    _stockCache yet, or never got the chance to run at all).
            try
            {
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            SELECT OnHandQty, ReservedQty FROM StoreStockCache
            WHERE CompanyID = @cid AND ItemID = @item
            LIMIT 1;";
                cmd.Parameters.AddWithValue("@cid", _companyId);
                cmd.Parameters.AddWithValue("@item", itemId > 0 ? itemId.ToString() : barcode);
                Debug.WriteLine($"TryGetCachedStock query params: cid={_companyId}, item={(itemId > 0 ? itemId.ToString() : barcode)}");
                using var rdr = cmd.ExecuteReader();
                if (rdr.Read())
                {
                    decimal onHand = rdr.IsDBNull(0) ? 0m : Convert.ToDecimal(rdr.GetDouble(0));
                    decimal reserved = rdr.IsDBNull(1) ? 0m : Convert.ToDecimal(rdr.GetDouble(1));
                    // Warm the in-memory cache too, so subsequent lookups this session are fast.
                    _stockCache[itemId > 0 ? itemId.ToString() : barcode] = (onHand, reserved);
                    return (onHand, reserved, true);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("TryGetCachedStock (SQLite fallback): " + ex.Message);
            }

            Debug.WriteLine($"TryGetCachedStock: MISS for itemId={itemId}, barcode='{barcode}' (checked memory + SQLite).");
            return (0m, 0m, false);
        }

 
        private async Task LoadProductsFromD365Async()
        {
            try
            {
                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(60);
                string apiUrl = $"{ApiBaseUrl}/api/item";
                var resp = await http.GetAsync(apiUrl).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    string err = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    ShowStatus($"API error {(int)resp.StatusCode}: {err}", false);
                    await LoadProductsFromSQLite();
                    SetD365Mode(true);
                    return;
                }

                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                JsonElement root;
                try { root = JsonSerializer.Deserialize<JsonElement>(json); }
                catch
                {
                    ShowStatus("D365 response parse error.", false);
                    await LoadProductsFromSQLite();
                    SetD365Mode(true);
                    return;
                }

                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                {
                    ShowStatus("API returned no products.", false);
                    await LoadProductsFromSQLite();
                    SetD365Mode(true);
                    return;
                }

                // ── Parse items into catalog/barcode map ───────────────────────────
                var localMap = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
                var localCatalog = new List<Product>();

                foreach (var item in root.EnumerateArray())
                {
                    string name = item.TryGetProperty("itemName", out var n) ? n.GetString() ?? ""
                                 : item.TryGetProperty("ItemName", out var n2) ? n2.GetString() ?? "" : "";

                    string barcode = item.TryGetProperty("barCode", out var bc) ? bc.GetString() ?? ""
                                    : item.TryGetProperty("BarCode", out var bc2) ? bc2.GetString() ?? "" : "";

                    decimal price = 0m;
                    if (item.TryGetProperty("sellingPrice", out var p) && p.ValueKind == JsonValueKind.Number)
                        price = p.GetDecimal();
                    else if (item.TryGetProperty("SellingPrice", out var p2) && p2.ValueKind == JsonValueKind.Number)
                        price = p2.GetDecimal();
                    int salesTaxId = 0;
                    if (item.TryGetProperty("salesTaxID", out var stx) && stx.ValueKind == JsonValueKind.Number)
                        salesTaxId = stx.GetInt32();
                    else if (item.TryGetProperty("SalesTaxID", out var stx2) && stx2.ValueKind == JsonValueKind.Number)
                        salesTaxId = stx2.GetInt32();

                    string category = "";
                    if (item.TryGetProperty("category", out var cat))
                        category = cat.ValueKind == JsonValueKind.Number ? cat.GetInt32().ToString() : cat.GetString() ?? "";
                    else if (item.TryGetProperty("Category", out var cat2))
                        category = cat2.ValueKind == JsonValueKind.Number ? cat2.GetInt32().ToString() : cat2.GetString() ?? "";

                    if (string.IsNullOrWhiteSpace(name)) continue;

                    int baseUomId = item.TryGetProperty("baseUOM", out var bu) && bu.ValueKind == JsonValueKind.Number
      ? bu.GetInt32() : 1;
                    string baseUomName = item.TryGetProperty("baseUOMName", out var bun) ? bun.GetString() ?? "" : "";

                    var availableUOMs = new List<UomDto>
{
    new UomDto
    {
        UomId = baseUomId,
        UomDescription = baseUomName,
        UnitsPerPack = 1,
        RetailPrice = price          // ← base UOM sells at the item's normal selling price
    }
};

                    if (item.TryGetProperty("packSizes", out var packs) && packs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var pack in packs.EnumerateArray())
                        {
                            int puom = pack.TryGetProperty("uomid", out var pu) ? pu.GetInt32() : 0;
                            var master = _uomMaster.FirstOrDefault(u => u.UomId == puom);

                            if (master != null)
                            {
                                decimal packRetail = pack.TryGetProperty("retailPrice", out var rp) && rp.ValueKind == JsonValueKind.Number
                                    ? rp.GetDecimal() : price;

                                int packUnits = 1;
                                if (pack.TryGetProperty("unitsPerPack", out var up) && up.ValueKind == JsonValueKind.Number)
                                {
                                    if (!up.TryGetInt32(out packUnits))
                                    {
                                        // Value is a number but not an "integer-shaped" token (e.g. "1.0", "2.00") —
                                        // GetInt32()/TryGetInt32() reject that even though ValueKind is Number.
                                        packUnits = up.TryGetDecimal(out decimal upDec)
                                            ? (int)Math.Round(upDec, MidpointRounding.AwayFromZero)
                                            : 1;
                                    }
                                }

                                availableUOMs.Add(new UomDto
                                {
                                    UomId = master.UomId,
                                    UomDescription = master.UomDescription,
                                    UnitsPerPack = packUnits,
                                    RetailPrice = packRetail
                                });
                            }
                        }
                    }

                    var prod = new Product
                    {
                        Name = name,
                        Price = price,
                        Barcode = barcode,
                        Category = category,
                        UOM = baseUomId,
                        AvailableUOMs = availableUOMs,
                        SalesTaxID = salesTaxId
                    };

                    localCatalog.Add(prod);

                    if (!string.IsNullOrWhiteSpace(prod.Barcode))
                    {
                        string padded = prod.Barcode.PadLeft(13, '0');
                        if (!localMap.ContainsKey(prod.Barcode)) localMap[prod.Barcode] = prod;
                        if (!localMap.ContainsKey(padded)) localMap[padded] = prod;
                    }
                }

                if (localCatalog.Count == 0)
                {
                    ShowStatus("API returned empty catalog.", false);
                    await LoadProductsFromSQLite();
                    SetD365Mode(true);
                    return;
                }

                // ── Commit BEFORE dispatching to UI ─────────────────────────────────
                _catalog = localCatalog;
                _barcodeMap = localMap;
                await SaveCatalogToLocalCacheAsync(localCatalog).ConfigureAwait(true);
                // Resolve ItemId for every product now that the catalog is loaded
                await LoadItemIdMapAsync().ConfigureAwait(true);
                foreach (var p in _catalog)
                    p.ItemId = ResolveItemId(p.Name, p.Barcode);

                this.BeginInvoke(new Action(() =>
                {
                    BuildAutocomplete();
                    BuildHotItems();
                    ShowStatus($"✓ Loaded {localCatalog.Count} products.", true);
                    SetD365Mode(true);
                }));
            }
            catch (Exception ex)
            {
                ShowStatus("D365 load failed: " + ex.Message, false);
                Debug.WriteLine("LoadProductsFromD365Async: " + ex);
                //await LoadProductsFromSQLite();
                await LoadProductsFromLocalCacheAsync();
                SetD365Mode(true);
            }
        }
        private async Task LoadProductsFromSQLite()
        {
            if (!System.IO.File.Exists(_dbPath)) { ShowStatus($"DB missing: {_dbPath}", false); return; }
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    using (var pragma = new SQLiteCommand("PRAGMA journal_mode=WAL;", conn))
                        pragma.ExecuteNonQuery();
                    using (var chk = new SQLiteCommand(
                        "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Item';", conn))
                    {
                        long exists = (long)(chk.ExecuteScalar() ?? 0L);
                        if (exists == 0) { ShowStatus("Table 'Item' not found in database!", false); return; }
                    }
                    const string sql = @"
                        SELECT ItemID, ItemName, SellingPrice, BarCode, CategoryID
                        FROM Item WHERE CompanyID = @CompanyID ORDER BY ItemName;";
                    using var cmd = new SQLiteCommand(sql, conn);
                    cmd.Parameters.AddWithValue("@CompanyID", _companyId);
                    using var reader = cmd.ExecuteReader();
                    var localMap = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
                    var localCatalog = new List<Product>();
                    while (reader.Read())
                    {
                        decimal price = reader.IsDBNull(reader.GetOrdinal("SellingPrice"))
                            ? 0m : Convert.ToDecimal(reader["SellingPrice"]);
                        var prod = new Product
                        {
                            Name = reader["ItemName"]?.ToString()?.Trim() ?? "Unknown",
                            Price = price,
                            Barcode = reader["BarCode"]?.ToString()?.Trim() ?? "",
                            Category = reader["CategoryID"]?.ToString() ?? "General"
                        };
                        if (string.IsNullOrWhiteSpace(prod.Name)) continue;
                        localCatalog.Add(prod);
                        if (!string.IsNullOrEmpty(prod.Barcode))
                        {
                            string raw = prod.Barcode, padded = raw.PadLeft(13, '0');
                            if (!localMap.ContainsKey(raw)) localMap[raw] = prod;
                            if (!localMap.ContainsKey(padded)) localMap[padded] = prod;
                        }
                    }
                    _barcodeMap = localMap;
                    _catalog = localCatalog;
                }).ConfigureAwait(false);

                this.BeginInvoke(new Action(() =>
                    ShowStatus($"✓ Loaded {_catalog.Count} products from SQLite.", true)));
            }
            catch (Exception ex) { ShowStatus($"DB load error: {ex.Message}", false); }
        }
        private DateTime GetLastSyncDateTimeUtc(string syncType)
        {
            try
            {
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = new SQLiteCommand(
                    "SELECT LastSyncDateTime FROM POS_SyncControl WHERE SyncType = @t LIMIT 1", conn);
                cmd.Parameters.AddWithValue("@t", syncType);
                object val = cmd.ExecuteScalar();

                if (val != null && val != DBNull.Value)
                {
                    string stored = val.ToString();

                    // Primary format: "dd-MM-yyyy HH.mm"  (local time)
                    if (DateTime.TryParseExact(
                            stored,
                            "dd-MM-yyyy HH.mm",
                            System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None,
                            out DateTime localDt))
                    {
                        // Convert local → UTC so it matches the API's UTC timestamps
                        return localDt.ToUniversalTime();
                    }

                    // Fallback: ISO 8601 (old records written with ToString("o"))
                    if (DateTime.TryParse(stored, null,
                            System.Globalization.DateTimeStyles.RoundtripKind,
                            out DateTime isoDt))
                    {
                        return isoDt.ToUniversalTime();
                    }
                }
            }
            catch (Exception ex) { Debug.WriteLine("GetLastSyncDateTimeUtc: " + ex.Message); }

            return DateTime.MinValue;   // triggers full sync
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  HELPER: write / update POS_SyncControl row.
        //  SyncType         = screen name, e.g. "SalesForm"
        //  LastSyncDateTime = local time in "dd-MM-yyyy HH.mm" for human readability
        // ─────────────────────────────────────────────────────────────────────────────
        private static void UpsertSyncControl(
            SQLiteConnection conn, SQLiteTransaction tx,
            string syncType)
        {
            string formatted = DateTime.Now.ToString("dd-MM-yyyy HH.mm");

            using var cmd = new SQLiteCommand(@"
        INSERT INTO POS_SyncControl (SyncType, LastSyncDateTime)
        VALUES (@type, @dt)
        ON CONFLICT(SyncType) DO UPDATE SET LastSyncDateTime = excluded.LastSyncDateTime",
                conn, tx);
            cmd.Parameters.AddWithValue("@type", syncType);
            cmd.Parameters.AddWithValue("@dt", formatted);
            cmd.ExecuteNonQuery();
        }
         


        private void SetD365Mode(bool d365)
        {
            _isD365Mode = d365;

            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => SetD365Mode(d365)));
                return;
            }

            PositionFooterButtons();

            // Payment is now collected via a popup at Tender time — the legacy
            // on-screen split/numpad controls stay hidden permanently.
            Control[] paymentControls = new Control[]
            {
        panelSplitCash, panelSplitUpi, panelSplitCard,
        panelNumpad, lblSplitBalance, btnSplitExact,
            };

            foreach (var ctrl in paymentControls)
                if (ctrl != null) { ctrl.Visible = false; ctrl.Enabled = false; }

            if (_pnlSaleTypeToggle != null) _pnlSaleTypeToggle.Enabled = true;

            if (lblInvoiceNo.Text.StartsWith("QUO-"))
                lblInvoiceNo.Text = SalesRepository.NextInvoiceNo();
        }
        private Control FindControlByName(Control parent, string name)
        {
            foreach (Control c in parent.Controls)
            {
                if (c.Name == name) return c;
                var found = FindControlByName(c, name);
                if (found != null) return found;
            }
            return null;
        }
     

        private void LockCartRows()
        {
            foreach (Control row in panelCartItems.Controls)
            {
                // Disable all buttons within each cart row
                foreach (Control c in row.Controls)
                    if (c is Button) c.Enabled = false;

                // Remove click-popup handler by making cursor default
                row.Cursor = Cursors.Default;
                // Remove all Click handlers on the row by resetting them
                // (simplest approach: just disable the whole row for interaction)
                row.Enabled = false;
            }
        }

      
         
        private void BuildFloatFooterLabel()
        {
            lblFloatDisplay = new Label
            {
                Text = FloatText(),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = ShiftState.IsOpen ? AccYellow : AccRed,
                BackColor = Color.Transparent,
                AutoSize = true,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            lblFloatDisplay.Click += (s, e) => OpenFloatManager();
            var tip = new ToolTip();
            tip.SetToolTip(lblFloatDisplay, "Click to open Float Entry");
            panelFooterBar.Controls.Add(lblFloatDisplay);
            lblFloatDisplay.BringToFront();
        }

        private void BuildStockReductionLabel()
        {
            if (lblStockReduction != null) return;
            var parent = lblGrandTotal.Parent;
            _totalsParentBaseH = parent.Height;

            lblStockReduction = new Label
            {
                Text = "📉 Stock to reduce: 0 unit(s)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = AccOrange,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.TopLeft,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Size = new Size(lblGrandTotal.Width, 20),
                Location = new Point(lblGrandTotal.Left, lblGrandTotal.Bottom + 4)
            };

            lblChargesInfo = new Label
            {
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = AccCyan,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.TopLeft,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Size = new Size(lblGrandTotal.Width, 20),
                Location = new Point(lblGrandTotal.Left, lblGrandTotal.Bottom + 28),
                Visible = false
            };

            parent.Controls.Add(lblStockReduction);
            parent.Controls.Add(lblChargesInfo);
            lblStockReduction.BringToFront();
            lblChargesInfo.BringToFront();
            LayoutTotalsExtras();
        }

        // Stacks: Grand total → stock reduction → charges, and grows the card to fit
        private void LayoutTotalsExtras()
        {
            if (lblStockReduction == null) return;
            var parent = lblStockReduction.Parent;
            if (parent == null) return;

            int y = lblGrandTotal.Bottom + 4;
            lblStockReduction.Top = y;
            y += lblStockReduction.Height + 2;

            if (lblChargesInfo != null && lblChargesInfo.Visible)
            {
                lblChargesInfo.Top = y;
                y += lblChargesInfo.Height + 2;
            }

            if (_totalsParentBaseH > 0)
                parent.Height = Math.Max(_totalsParentBaseH, y + 6);
        }

        private void UpdateStockReductionDisplay()
        {
            if (lblStockReduction == null) return;

            // Group by item first, so the same item in two UOMs is combined,
            // and different items stay separate.
            var groups = _cart
                .Where(i => i.Qty > 0)
                .GroupBy(i => i.ItemId > 0 ? "id:" + i.ItemId : "nm:" + i.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    Name = g.First().Name,
                    Base = g.Sum(i => i.Qty * GetUnitsPerPackForCartItem(i)),
                    Detail = string.Join(" + ", g.Select(i => $"{i.Qty:0.##} {i.UOMName}".Trim()))
                })
                .ToList();

            if (groups.Count == 0)
            {
                lblStockReduction.Text = "📉 Stock to reduce: 0 unit(s)";
                lblStockReduction.ForeColor = TextMuted;
                lblStockReduction.Height = 20;
                _stockTip.SetToolTip(lblStockReduction, "");
                LayoutTotalsExtras();
                return;
            }

            decimal total = groups.Sum(g => g.Base);
            string Short(string s) => s.Length > 24 ? s.Substring(0, 22) + "…" : s;

            const int MAX_LINES = 4;
            var sb = new StringBuilder($"📉 Stock to reduce: {total:0.##} unit(s) · {groups.Count} item(s)");
            foreach (var g in groups.Take(MAX_LINES))
                sb.Append($"\n   {Short(g.Name)}: {g.Detail} = {g.Base:0.##}");
            if (groups.Count > MAX_LINES)
                sb.Append($"\n   … +{groups.Count - MAX_LINES} more");

            lblStockReduction.Text = sb.ToString();
            lblStockReduction.ForeColor = AccOrange;
            lblStockReduction.Height = 8 + 15 * (1 + Math.Min(groups.Count, MAX_LINES) + (groups.Count > MAX_LINES ? 1 : 0));

            // full breakdown on hover
            _stockTip.SetToolTip(lblStockReduction,
                string.Join("\n", groups.Select(g => $"{g.Name}: {g.Detail} = {g.Base:0.##} unit(s)")));

            LayoutTotalsExtras();
        }

        private void UpdateChargesDisplay()
        {
            if (lblChargesInfo == null) return;

            if (_charges.Count == 0)
            {
                lblChargesInfo.Visible = false;
                LayoutTotalsExtras();
                return;
            }

            decimal allocated = _cart.Sum(i => i.Charges);          // By Qty / Equally → on lines
            decimal fixedCo = FixedCompanyCharges();               // Fixed → grand total only
            decimal vendor = VendorChargesTotal();                // recorded only

            var sb = new StringBuilder();
            if (!_chargesAllocated)
            {
                sb.Append("⚠ Charges not allocated — Charges → Allocate");
                lblChargesInfo.ForeColor = AccOrange;
            }
            else
            {
                sb.Append($"➕ Charges: {Fmt(allocated + fixedCo)}");
                if (allocated > 0) sb.Append($"\n   Allocated to lines: {Fmt(allocated)}");
                if (fixedCo > 0) sb.Append($"\n   Fixed (all items): {Fmt(fixedCo)}");
                if (vendor > 0) sb.Append($"\n   Vendor (recorded only): {Fmt(vendor)}");
                lblChargesInfo.ForeColor = AccCyan;
            }

            lblChargesInfo.Text = sb.ToString();
            lblChargesInfo.Height = 8 + 15 * (sb.ToString().Split('\n').Length);
            lblChargesInfo.Visible = true;
            LayoutTotalsExtras();
        }

        private void UpdateTotals()
        {
            decimal gross = _cart.Sum(i => i.Price * i.Qty);
            decimal discAmt = _cart.Sum(i => i.DiscountAmt);
            decimal tax = _taxAlreadyIncluded ? 0m : _cart.Sum(i => i.TaxAmt);
            decimal grand = GrandTotal();     // single source of truth (company fixed charges + rounding)
            _subtotal = gross;

            lblSubtotalVal.Text = Fmt(gross);
            lblDiscountVal.Text = "- " + Fmt(discAmt);
            lblTaxVal.Text = Fmt(tax);
            lblGrandTotal.Text = Fmt(grand);
            lblItemCount.Text = _cart.Sum(i => i.Qty) + " item(s)";

            UpdateSplitDisplay();
            UpdateGrandTotalBigDisplay();
            UpdateStockReductionDisplay();
            UpdateChargesDisplay();
            RefreshChargesButtonLabel();
        }
        private void RefreshFloatLabel()
        {
            if (lblFloatDisplay == null || lblFloatDisplay.IsDisposed) return;
            lblFloatDisplay.Text = FloatText();
            lblFloatDisplay.ForeColor = ShiftState.IsOpen
                ? (ShiftState.CurrentFloat <= 0 ? AccRed : AccYellow)
                : AccRed;
        }

        private string FloatText() =>
            ShiftState.IsOpen
                ? $"🪙 Float: {Fmt(ShiftState.CurrentFloat)}"
                : "🪙 No shift open";

        private void OpenFloatManager()
        {
            ShowStatus(ShiftState.IsOpen
                ? $"🪙 Float: {Fmt(ShiftState.CurrentFloat)} — shifts are managed from the Shift screen."
                : "No shift open — open one from the Shift screen.", true);
        }

        private void PositionFooterButtons()
        {
            if (panelFooterBar == null) return;

            int h = panelFooterBar.Height;
            int btnH = 28;
            int btnY = Math.Max(2, (h - btnH) / 2);
            int x = 8;

            // Left side — source toggle
            var btnToggle = panelFooterBar.Controls
                .OfType<Button>()
                .FirstOrDefault(b => b.Name == "btnToggleSource");
            if (btnToggle != null)
            {
                btnToggle.Size = new Size(btnToggle.Width, btnH);
                btnToggle.Location = new Point(x, btnY);
                x += btnToggle.Width + 6;
            }

            // Right side — work from right edge inward
            int rx = panelFooterBar.Width - 8;

            // Float label (rightmost)
            if (lblFloatDisplay != null)
            {
                lblFloatDisplay.Location = new Point(
                    rx - lblFloatDisplay.Width,
                    (h - lblFloatDisplay.Height) / 2);
                rx -= lblFloatDisplay.Width + 10;
            }

            // Reprint button — just left of float label
            if (btnPrintLast != null)
            {
                btnPrintLast.Size = new Size(104, btnH);
                btnPrintLast.Location = new Point(rx - 104, btnY);
                rx -= 110;
            }
            if (btnCharges != null)
            {
                btnCharges.Size = new Size(120, btnH);
                btnCharges.Location = new Point(rx - 120, btnY);
                rx -= 126;
            }

            // Day End button — just left of reprint
            var btnDayEnd = panelFooterBar.Controls
                .OfType<Button>()
                .FirstOrDefault(b => b.Text.Contains("Day End"));
            if (btnDayEnd != null)
            {
                btnDayEnd.Size = new Size(130, btnH);
                btnDayEnd.Location = new Point(rx - 130, btnY);
            }
            btnCharges?.BringToFront();
            btnPrintLast?.BringToFront();
            lblFloatDisplay?.BringToFront();
        }
        private void ShowChargesDialog()
        {
            if (_cart.Count == 0 || _cart.All(i => i.Qty <= 0))
            {
                ShowStatus("Add items to the cart before adding charges.", false);
                return;
            }

            float k = this.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * k);

            int W = S(800), H = S(440), M = S(16);
            Color rowBg = Color.FromArgb(36, 40, 52);
            Color fieldBg = Color.FromArgb(44, 48, 60);

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(22, 26, 36),
                ClientSize = new Size(W, H),
                KeyPreview = true,
                ShowInTaskbar = false,
                AutoScaleMode = AutoScaleMode.None
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, S(14));
            dlg.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); } };

            var pnlHead = new Panel { BackColor = Color.FromArgb(42, 46, 58), Size = new Size(W, S(50)), Location = Point.Empty };
            pnlHead.Controls.Add(new Label
            {
                Text = "Order Charges",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W - S(70), S(50)),
                Location = new Point(M, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            var btnX = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI Symbol", 11F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(S(44), S(50)),
                Location = new Point(W - S(44), 0),
                Cursor = Cursors.Hand,
                UseCompatibleTextRendering = false
            };
            btnX.FlatAppearance.BorderSize = 0;
            btnX.Click += (s, e) => dlg.Close();
            pnlHead.Controls.Add(btnX);
            dlg.Controls.Add(pnlHead);

            int delW = S(40);
            void ApplyColumns(TableLayoutPanel t)
            {
                t.ColumnCount = 7;
                t.ColumnStyles.Clear();
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));   // Charge
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));   // Amount
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));   // Currency
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));   // Apply To
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));   // Distribution
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));   // In company currency
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, delW));
            }

            int listTop = S(86), listH = S(250), listW = W - M * 2;
            int innerW = listW - SystemInformation.VerticalScrollBarWidth;

            var hdr = new TableLayoutPanel
            {
                Location = new Point(M, S(58)),
                Size = new Size(innerW, S(22)),
                BackColor = Color.Transparent,
                RowCount = 1,
                Margin = Padding.Empty
            };
            ApplyColumns(hdr);
            hdr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            string[] caps = { "CHARGE", "AMOUNT", "CURRENCY", "APPLY TO", "DISTRIBUTION", "IN COMPANY CURR.", "" };
            for (int i = 0; i < caps.Length; i++)
                hdr.Controls.Add(new Label
                {
                    Text = caps[i],
                    Font = new Font("Segoe UI", 7F, FontStyle.Bold),
                    ForeColor = TextMuted,
                    BackColor = Color.Transparent,
                    Dock = DockStyle.Fill,
                    TextAlign = i == 5 ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
                    Padding = new Padding(S(4), 0, 0, 0)
                }, i, 0);
            dlg.Controls.Add(hdr);

            var listPanel = new Panel
            {
                Location = new Point(M, listTop),
                Size = new Size(listW, listH),
                AutoScroll = true,
                BackColor = Color.FromArgb(28, 32, 42)
            };
            dlg.Controls.Add(listPanel);

            ComboBox DarkCombo()
            {
                var c = new ComboBox
                {
                    Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                    ForeColor = TextWhite,
                    BackColor = fieldBg,
                    FlatStyle = FlatStyle.Flat,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    DrawMode = DrawMode.OwnerDrawFixed,
                    ItemHeight = S(22),
                    Anchor = AnchorStyles.Left | AnchorStyles.Right,
                    Margin = new Padding(S(3), 0, S(3), 0)
                };
                c.DrawItem += (s, e) =>
                {
                    if (e.Index < 0) { e.Graphics.FillRectangle(new SolidBrush(fieldBg), e.Bounds); return; }
                    bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                    using (var b = new SolidBrush(hot ? Color.FromArgb(45, 110, 255) : fieldBg))
                        e.Graphics.FillRectangle(b, e.Bounds);
                    TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font,
                        new Rectangle(e.Bounds.X + S(4), e.Bounds.Y, e.Bounds.Width - S(4), e.Bounds.Height),
                        TextWhite, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                };
                return c;
            }

            void RenderRows()
            {
                listPanel.SuspendLayout();
                foreach (Control old in listPanel.Controls.Cast<Control>().ToList()) { listPanel.Controls.Remove(old); old.Dispose(); }

                int y = S(4), rowH = S(44);
                for (int i = 0; i < _charges.Count; i++)
                {
                    var chg = _charges[i];
                    int idx = i;
                    if (chg.CurrencyID <= 0) chg.CurrencyID = _currencyId;
                    if (chg.ApplyTo != APPLY_VENDOR && chg.ApplyTo != APPLY_COMPANY) chg.ApplyTo = APPLY_COMPANY;

                    var row = new TableLayoutPanel
                    {
                        Location = new Point(S(2), y),
                        Size = new Size(innerW - S(4), rowH),
                        BackColor = rowBg,
                        RowCount = 1,
                        Margin = Padding.Empty
                    };
                    ApplyColumns(row);
                    row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                    row.Region = MakeRoundedRegion(row.Size, S(8));

                    // single Dirty: clears stale allocation, refreshes cart + totals
                    void Dirty()
                    {
                        foreach (var l in _cart) l.Charges = 0m;
                        _chargesAllocated = false;
                        RefreshChargesButtonLabel();
                        RefreshCart();
                        UpdateTotals();
                    }

                    // Charge type
                    var cmbType = DarkCombo();
                    foreach (var c in _chargesMaster) cmbType.Items.Add(c.ChargesName);
                    int sel = _chargesMaster.FindIndex(c => c.ChargesID == chg.ChargesID);
                    cmbType.SelectedIndex = sel >= 0 ? sel : -1;

                    // Amount
                    var txtAmt = new TextBox
                    {
                        Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                        ForeColor = TextWhite,
                        BackColor = fieldBg,
                        BorderStyle = BorderStyle.FixedSingle,
                        TextAlign = System.Windows.Forms.HorizontalAlignment.Right,
                        Anchor = AnchorStyles.Left | AnchorStyles.Right,
                        Margin = new Padding(S(3), 0, S(3), 0),
                        Text = chg.Amount > 0 ? chg.Amount.ToString("F2") : ""
                    };

                    // Currency
                    var cmbCur = DarkCombo();
                    cmbCur.DropDownWidth = S(240);
                    foreach (var c in _currencies) cmbCur.Items.Add(CurrencyLabel(c));
                    int curIdx = _currencies.FindIndex(c => c.CurrencyID == chg.CurrencyID);
                    cmbCur.SelectedIndex = curIdx >= 0 ? curIdx : -1;

                    // Apply To
                    var cmbApply = DarkCombo();
                    cmbApply.Items.AddRange(new object[] { "Vendor", "Company" });
                    cmbApply.SelectedIndex = chg.ApplyTo == APPLY_VENDOR ? 0 : 1;

                    // Distribution
                    var cmbDist = DarkCombo();
                    cmbDist.Items.AddRange(new object[] { "Fixed", "By Quantity", "Equally" });
                    cmbDist.SelectedIndex = Math.Max(0, chg.Type - 1);

                    // Converted amount
                    var lblCo = new Label
                    {
                        Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                        ForeColor = AccCyan,
                        BackColor = Color.Transparent,
                        AutoSize = false,
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleRight,
                        AutoEllipsis = true,
                        Padding = new Padding(0, 0, S(6), 0)
                    };

                    void Recalc(bool markDirty = true)
                    {
                        var ch = _charges[idx];
                        bool foreign = ch.CurrencyID != DocCurrencyId && ch.Amount > 0;
                        bool ok = TryConvertChargeAmount(ch.Amount, ch.CurrencyID, DocCurrencyId, out decimal conv);
                        ch.CompanyAmount = conv;

                        bool vendor = ch.ApplyTo == APPLY_VENDOR;
                        cmbDist.Enabled = !vendor;

                        if (vendor)
                        {
                            lblCo.Text = ch.Amount > 0 ? "Recorded only" : "—";
                            lblCo.ForeColor = TextMuted;
                        }
                        else
                        {
                            lblCo.Text = !foreign ? "—" : ok ? "≈ " + Fmt(conv) : "No rate";
                            lblCo.ForeColor = !foreign ? TextMuted : ok ? AccCyan : AccOrange;
                        }
                        if (markDirty) Dirty();
                    }

                    // Handlers are attached AFTER initial values are set, so building rows doesn't fire them
                    cmbType.SelectedIndexChanged += (s, e) =>
                    {
                        if (cmbType.SelectedIndex < 0) return;
                        var picked = _chargesMaster[cmbType.SelectedIndex];
                        _charges[idx].ChargesID = picked.ChargesID;
                        _charges[idx].ChargesName = picked.ChargesName;
                        Dirty();
                    };
                    txtAmt.TextChanged += (s, e) =>
                    {
                        decimal.TryParse(txtAmt.Text, out decimal amt);
                        _charges[idx].Amount = amt;
                        Recalc();
                    };
                    cmbCur.SelectedIndexChanged += (s, e) =>
                    {
                        if (cmbCur.SelectedIndex < 0) return;
                        _charges[idx].CurrencyID = _currencies[cmbCur.SelectedIndex].CurrencyID;
                        Recalc();
                    };
                    cmbApply.SelectedIndexChanged += (s, e) =>
                    {
                        _charges[idx].ApplyTo = cmbApply.SelectedIndex == 0 ? APPLY_VENDOR : APPLY_COMPANY;
                        Recalc();
                    };
                    cmbDist.SelectedIndexChanged += (s, e) =>
                    {
                        _charges[idx].Type = cmbDist.SelectedIndex + 1;
                        Dirty();
                    };

                    Recalc(false);   // initial paint only – opening the dialog must not un-allocate

                    var btnDel = new Button
                    {
                        Text = "✕",
                        Font = new Font("Segoe UI Symbol", 10F, FontStyle.Bold),
                        ForeColor = AccRed,
                        BackColor = Color.Transparent,
                        FlatStyle = FlatStyle.Flat,
                        Size = new Size(S(30), S(28)),
                        Anchor = AnchorStyles.None,
                        Cursor = Cursors.Hand,
                        UseCompatibleTextRendering = false
                    };
                    btnDel.FlatAppearance.BorderSize = 0;
                    btnDel.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 36, 40);
                    btnDel.Click += (s, e) =>
                    {
                        _charges.RemoveAt(idx);
                        if (_charges.Count > 0 && _chargesAllocated) AllocateChargesCore();
                        else
                        {
                            foreach (var l in _cart) l.Charges = 0m;
                            _chargesAllocated = false;
                            RefreshCart();
                            UpdateTotals();
                            RefreshChargesButtonLabel();
                        }
                        RenderRows();
                    };

                    row.Controls.Add(cmbType, 0, 0);
                    row.Controls.Add(txtAmt, 1, 0);
                    row.Controls.Add(cmbCur, 2, 0);
                    row.Controls.Add(cmbApply, 3, 0);
                    row.Controls.Add(cmbDist, 4, 0);
                    row.Controls.Add(lblCo, 5, 0);
                    row.Controls.Add(btnDel, 6, 0);

                    listPanel.Controls.Add(row);
                    y += rowH + S(6);
                }
                listPanel.ResumeLayout();
            } 

            int btnY = listTop + listH + S(12), btnH = S(36);
            int gap = S(12), btnW = (listW - gap * 2) / 3;

            Button MakeBtn(string text, Color bg, Color fg, int x)
            {
                var b = new Button
                {
                    Text = text,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                    ForeColor = fg,
                    BackColor = bg,
                    FlatStyle = FlatStyle.Flat,
                    Size = new Size(btnW, btnH),
                    Location = new Point(x, btnY),
                    Cursor = Cursors.Hand,
                    UseCompatibleTextRendering = false
                };
                b.FlatAppearance.BorderSize = 0;
                b.Region = MakeRoundedRegion(b.Size, S(8));
                return b;
            }

            var btnAdd = MakeBtn("＋  Add Charge", AccBlue, Color.White, M);
            btnAdd.Click += (s, e) =>
            {
                if (_charges.Count > 0)
                {
                    string err = ValidateCharge(_charges[_charges.Count - 1], _charges.Count - 1);
                    if (err != null) { ShowStatus(err, false); return; }
                }
                _charges.Add(new SaleCharge { Type = 1, CurrencyID = _currencyId, ApplyTo = APPLY_COMPANY });
                _chargesAllocated = false;
                RefreshChargesButtonLabel();
                RenderRows();
                listPanel.ScrollControlIntoView(listPanel.Controls[listPanel.Controls.Count - 1]);
            };

            var btnAllocate = MakeBtn("⚡  Allocate", AccGreen, Color.White, M + btnW + gap);
            btnAllocate.Click += (s, e) => AllocateCharges();

            var btnDone = MakeBtn("Done", Color.FromArgb(44, 48, 60), TextMuted, M + (btnW + gap) * 2);
            btnDone.Click += (s, e) => dlg.Close();

            dlg.Controls.AddRange(new Control[] { btnAdd, btnAllocate, btnDone });

            dlg.Controls.Add(new Label
            {
                Text = "Company charges: Fixed → Grand Total only; By Quantity / Equally → distributed across lines on Allocate.\n" +
                       "Vendor charges are recorded only — not allocated and not added to the Grand Total.",
                Font = new Font("Segoe UI", 7.5F, FontStyle.Italic),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(listW, S(34)),
                Location = new Point(M, btnY + btnH + S(8))
            });

            dlg.ClientSize = new Size(W, btnY + btnH + S(8) + S(34) + S(14));
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, S(14));

            dlg.ShowDialog(this);
            RefreshChargesButtonLabel();
        }
        private const int APPLY_VENDOR = 1, APPLY_COMPANY = 2;

        private int DocCurrencyId => _currencyId;
        private readonly Dictionary<int, decimal> _currencyExRate = new();

        private void RebuildCurrencyExRates()
        {
            _currencyExRate.Clear();
            foreach (var g in _exchangeRates.Where(x => x.Active && x.Rate > 0).GroupBy(x => x.CurrencyId))
                _currencyExRate[g.Key] = g.OrderByDescending(x => x.EffectiveDate).First().Rate;
        }

        private bool TryConvertChargeAmount(decimal amt, int fromCur, int toCur, out decimal result)
        {
            result = amt;
            if (amt <= 0) { result = 0m; return true; }
            if (fromCur <= 0 || toCur <= 0 || fromCur == toCur) return true;

            bool fromIsCompany = fromCur == _currencyId;
            bool toIsCompany = toCur == _currencyId;
            _currencyExRate.TryGetValue(fromCur, out decimal fromRate);
            _currencyExRate.TryGetValue(toCur, out decimal toRate);

            if (fromIsCompany) { if (toRate <= 0) return false; result = Math.Round(amt * toRate, 2); return true; }
            if (toIsCompany) { if (fromRate <= 0) return false; result = Math.Round(amt / fromRate, 2); return true; }
            if (fromRate <= 0 || toRate <= 0) return false;
            result = Math.Round(amt * toRate / fromRate, 2);
            return true;
        }

        private decimal ConvertChargeAmount(decimal amt, int fromCur, int toCur)
        {
            TryConvertChargeAmount(amt, fromCur, toCur, out decimal r);
            return r;
        }

        // Totals that hit the sale. Vendor charges are recorded only.
        private decimal CompanyChargesTotal() =>
            _charges.Where(c => c.ApplyTo == APPLY_COMPANY).Sum(c => c.CompanyAmount);
        private decimal FixedCompanyCharges() =>
            _charges.Where(c => c.ApplyTo == APPLY_COMPANY && c.Type == 1).Sum(c => c.CompanyAmount);
        private decimal VendorChargesTotal() =>
            _charges.Where(c => c.ApplyTo == APPLY_VENDOR).Sum(c => c.CompanyAmount);

        private string ValidateCharge(SaleCharge c, int index)
        {
            if (c.ChargesID <= 0) return $"Row {index + 1}: Please select a charge type.";
            if (c.Amount <= 0) return $"Row {index + 1}: Amount must be greater than 0.";
            if (c.CurrencyID <= 0) return $"Row {index + 1}: Currency is required.";
            return null;
        }

        // Mirrors handleAllocateWithForm(): only Company charges are allocated.
        private decimal AllocateChargesCore()
        {
            foreach (var l in _cart) l.Charges = 0m;
            foreach (var c in _charges)
                c.CompanyAmount = ConvertChargeAmount(c.Amount, c.CurrencyID, DocCurrencyId);

            var active = _cart.Where(l => l.Qty > 0).ToList();
            decimal fixedTotal = 0m;

            if (active.Count > 0)
            {
                decimal totalQty = active.Sum(l => l.Qty * GetUnitsPerPackForCartItem(l));

                foreach (var charge in _charges.Where(c => c.ApplyTo == APPLY_COMPANY))
                {
                    decimal amt = charge.CompanyAmount;
                    if (amt <= 0) continue;
                    if (charge.Type == 1) { fixedTotal += amt; continue; }   // Fixed → Grand Total only

                    foreach (var line in active)
                    {
                        decimal share = 0m;
                        if (charge.Type == 3)
                            share = amt / active.Count;
                        else if (charge.Type == 2 && totalQty > 0)
                            share = amt / totalQty * (line.Qty * GetUnitsPerPackForCartItem(line));
                        line.Charges = Math.Round(line.Charges + share, 2);
                    }
                }
            }

            _chargesAllocated = _charges.Count > 0;
            RefreshCart();
            UpdateTotals();
            RefreshChargesButtonLabel();
            return fixedTotal;
        }

        private void AllocateCharges()
        {
            if (_charges.Count == 0) { ShowStatus("No charges to allocate.", false); return; }

            for (int i = 0; i < _charges.Count; i++)
            {
                string err = ValidateCharge(_charges[i], i);
                if (err != null) { ShowStatus(err, false); return; }
            }

            if (_cart.Count == 0 || _cart.All(l => l.Qty <= 0))
            { ShowStatus("Add items with quantity before allocating charges.", false); return; }

            var noRate = _charges
                .Where(c => !TryConvertChargeAmount(c.Amount, c.CurrencyID, DocCurrencyId, out _))
                .ToList();

            decimal fixedTotal = AllocateChargesCore();

            if (noRate.Count > 0)
                ShowStatus($"⚠ No exchange rate for {noRate.Count} charge(s) — amount used as entered.", false);
            else
                ShowStatus(fixedTotal > 0
                    ? $"✓ Charges allocated. Fixed charges {Fmt(fixedTotal)} added to Grand Total."
                    : "✓ Charges allocated.", true);
        }

        private void InvalidateChargeAllocation()
        {
            if (_charges.Count == 0) return;
            foreach (var l in _cart) l.Charges = 0m;
            if (_chargesAllocated) ShowStatus("⚠ Quantity changed — please Allocate charges again.", false);
            _chargesAllocated = false;
            RefreshChargesButtonLabel();
        }
        // ══════════════════════════════════════════════════════════════════════
        //  ONLINE CHECK
        // ══════════════════════════════════════════════════════════════════════
        private static async Task<bool> IsOnlineAsync()
        {
            try
            {
                var url = ApiBaseUrl?.Trim();
                if (string.IsNullOrWhiteSpace(url)) return false;
                if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

                int port = uri.Port > 0 ? uri.Port : (uri.Scheme == Uri.UriSchemeHttps ? 443 : 80);
                using var client = new TcpClient();
                using var cts = new CancellationTokenSource(1500);   // covers DNS + connect
                await client.ConnectAsync(uri.Host, port, cts.Token).ConfigureAwait(false);
                return client.Connected;
            }
            catch { return false; }
        }

        private async Task<bool> GetOnlineAsync()
        {
            if (_onlineCache.HasValue && (DateTime.UtcNow - _onlineChecked).TotalSeconds < ONLINE_CACHE_SECONDS)
                return _onlineCache.Value;

            bool r = await IsOnlineAsync().ConfigureAwait(false);
            _onlineCache = r;
            _onlineChecked = DateTime.UtcNow;
            return r;
        }

        // Sync version is kept for existing callers, but never blocks when a value is cached.
        private bool GetOnline()
        {
            if (_onlineCache.HasValue)
            {
                if ((DateTime.UtcNow - _onlineChecked).TotalSeconds >= ONLINE_CACHE_SECONDS)
                    _ = GetOnlineAsync();              // refresh in background, return last known
                return _onlineCache.Value;
            }
            return Task.Run(GetOnlineAsync).GetAwaiter().GetResult();   // cold start only
        }
        private static readonly string ConnStr =
    $"Data Source={_dbPath};Version=3;Pooling=True;Journal Mode=WAL;Synchronous=Normal;";
        private static readonly object _schemaLock = new();

        private void LoadCompanyInfo()
        {
            try
            {
                _companyName = "Purplemoon";
                _companyAddress = "Address";
                _companyPhone = "23456765432";
            }
            catch { }
        }


        // ══════════════════════════════════════════════════════════════════════
        //  RECEIPT DATA
        // ══════════════════════════════════════════════════════════════════════
        private ReceiptData PrepareReceiptData()
        {
            var data = new ReceiptData
            {
                InvoiceNo = lblInvoiceNo.Text,
                CompanyName = _companyName ?? "ABC",
                CompanyAddress = _companyAddress ?? "",
                CompanyPhone = _companyPhone ?? "",
                CustomerVat = _customerVatValue,
                CustomerName = string.IsNullOrWhiteSpace(_customerNameValue) ? "Walk-in" : _customerNameValue,
                CustomerAddress = _customerAddressValue,
                CashierName = lblOperator.Text ?? "ADMIN",
                SaleDate = DateTime.Now,
                CurrencySymbol = _currencySymbol,
                Subtotal = _subtotal,
                DiscountTotal = _cart.Sum(i => i.DiscountAmt),
                TaxTotal = _cart.Sum(i => i.TaxAmt),
                GrandTotal = GrandTotal(),
                PaidCash = _splitCash,
                SalesOfficeInfo = _salesOfficeInfo,
                PaidDigital = _splitUpi,
                DigitalMethodName = "Bank Transfer",
                PaidCard = _splitCard,
                Change = (_splitCash + _splitUpi + _splitCard) - GrandTotal(),
                IsQuotation = false,

            };
            foreach (var item in _cart)
                data.Lines.Add(new ReceiptLine
                {
                    StockCode = item.Barcode,
                    Name = item.Name,
                    Qty = item.Qty,
                    UOM = item.UOMName,
                    UnitPrice = item.Price,
                    DiscountPct = item.DiscountPct,
                    LineTotal = item.Total
                });
            return data;
        }


        private string Fmt(decimal v) => $"{_currencySymbol} {v.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
        private string FmtShort(decimal v) => $"{_currencySymbol} {v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";



        // ══════════════════════════════════════════════════════════════════════
        //  CUSTOMER SEARCH
        // ══════════════════════════════════════════════════════════════════════
        private async Task SearchCustomersAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) { HideCustomerDropdown(); return; }
            try
            {
                _customerNames.Clear();
                bool loaded = false;
                if (GetOnline())
                {
                    try
                    {
                        var api = new ApiService();
                        string json = await api.GetAsync($"api/companies/search?companyId={_companyId}").ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(json))
                        {
                            var all = JsonSerializer.Deserialize<List<string>>(json,
                                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<string>();
                            _customerNames = all
                                .Where(n => n.Contains(query, StringComparison.OrdinalIgnoreCase))
                                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
                            if (_customerNames.Count > 0) { BindCustomerDropdown(); loaded = true; }
                        }
                    }
                    catch (Exception ex) { Debug.WriteLine("API Customer: " + ex.Message); }
                }
                if (!loaded)
                    await SearchCustomersFromSQLite(query).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("SearchCustomersAsync: " + ex.Message); HideCustomerDropdown(); }
        }

        private async Task SearchCustomersFromSQLite(string query)
        {
            if (!System.IO.File.Exists(_dbPath)) { HideCustomerDropdown(); return; }
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    const string sql = @"
                        SELECT DISTINCT CustomerName FROM CustomerMaster
                        WHERE CustomerName LIKE @q AND Status = 1
                        ORDER BY CustomerName LIMIT 50;";
                    using var cmd = new SQLiteCommand(sql, conn);
                    cmd.Parameters.AddWithValue("@q", "%" + query + "%");
                    using var r = cmd.ExecuteReader();
                    _customerNames.Clear();
                    while (r.Read())
                    {
                        string name = r["CustomerName"]?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(name)) _customerNames.Add(name);
                    }
                }).ConfigureAwait(false);
                if (_customerNames.Count > 0) BindCustomerDropdown(); else HideCustomerDropdown();
            }
            catch (Exception ex) { Debug.WriteLine("SQLite Customer: " + ex.Message); HideCustomerDropdown(); }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  UPI / DIGITAL PAYMENT PANEL
        //  In pending-invoice mode: shows Bank Transfer dialog only.
        //  In normal mode: shows full digital payment dialog.
        // ══════════════════════════════════════════════════════════════════════
        private void panelSplitUpi_Click(object sender, EventArgs e)
        {
            SetActiveSplit("upi");
            decimal grand = GrandTotal();
            decimal others = _splitCash + _splitCard;
            decimal upiAmt = _splitUpi > 0 ? _splitUpi : Math.Max(0, grand - others);
            if (upiAmt <= 0) upiAmt = grand;

            ShowBankTransferOnlyDialog(upiAmt);
            UpdateSplitDisplay();
        }

        // ── Bank Transfer dialog (pending invoice mode) ────────────────────────
        // ── Bank Transfer dialog (pending invoice mode) ────────────────────────
        private async void ShowBankTransferOnlyDialog(decimal amount)
        {
            if (_bankAccounts == null || _bankAccounts.Count == 0)
                _bankAccounts = await SalesOrderApi.GetAllBanksAsync(_companyId).ConfigureAwait(true);

            string invoice = lblInvoiceNo.Text;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(420, 340),
                ShowInTaskbar = false,
                KeyPreview = true
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);

            // ── Header ───────────────────────────────────────────────────────
            var pnlHead = new Panel { BackColor = Color.FromArgb(42, 46, 58), Size = new Size(420, 50), Location = Point.Empty };
            pnlHead.Controls.Add(new Label
            {
                Text = "🏦  Bank Transfer",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(370, 50),
                Location = new Point(16, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            var btnX = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(44, 50),
                Location = new Point(376, 0),
                Cursor = Cursors.Hand
            };
            btnX.FlatAppearance.BorderSize = 0;
            btnX.Click += (s, ev) => dlg.Close();
            pnlHead.Controls.Add(btnX);
            dlg.Controls.Add(pnlHead);

            // ── Amount ───────────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = Fmt(amount),
                Font = new Font("Segoe UI", 26F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(420, 54),
                Location = new Point(0, 54),
                TextAlign = ContentAlignment.MiddleCenter
            });

            // ── Bank selector ────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = "Select Bank",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 118)
            });

            var cmbBank = new ComboBox
            {
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(380, 32),
                Location = new Point(20, 140)
            };

            if (_bankAccounts.Count == 0)
            {
                cmbBank.Items.Add("No bank accounts configured");
                cmbBank.Enabled = false;
            }
            else
            {
                foreach (var b in _bankAccounts) cmbBank.Items.Add(b.BankName);
            }
            dlg.Controls.Add(cmbBank);

            var lblDetails = new Label
            {
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 90),
                Location = new Point(20, 180),
                TextAlign = ContentAlignment.TopLeft
            };
            dlg.Controls.Add(lblDetails);

            void RefreshDetails()
            {
                if (_bankAccounts.Count == 0 || cmbBank.SelectedIndex < 0 || cmbBank.SelectedIndex >= _bankAccounts.Count)
                {
                    lblDetails.Text = "";
                    _selectedBankAccount = null;
                    return;
                }
                var b = _bankAccounts[cmbBank.SelectedIndex];
                _selectedBankAccount = b;
                lblDetails.Text =
                    $"Account No: {b.AccountNumber}\n" +
                    $"Branch:     {b.Branch}\n" +
                    $"Ref:        {invoice}   Amt: {Fmt(amount)}";
            }
            cmbBank.SelectedIndexChanged += (s, ev) => RefreshDetails();
            if (_bankAccounts.Count > 0) cmbBank.SelectedIndex = 0;

            // ── Buttons ──────────────────────────────────────────────────────
            var btnConfirm = new Button
            {
                Text = "✓  Confirm Bank Transfer",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccGreen,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(240, 40),
                Location = new Point(20, 284),
                Cursor = Cursors.Hand
            };
            btnConfirm.FlatAppearance.BorderSize = 0;
            btnConfirm.Click += (s, ev) =>
            {
                if (_bankAccounts.Count > 0 && _selectedBankAccount == null)
                {
                    ShowStatus("⛔ Please select a bank account.", false);
                    return;
                }
                _splitUpi = amount;
                _selectedUpiMethodName = _selectedBankAccount?.BankName ?? "Bank Transfer";
                UpdateSplitDisplay();
                dlg.Close();
            };

            var btnCancel = new Button
            {
                Text = "Cancel",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(130, 40),
                Location = new Point(272, 284),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Click += (s, ev) => dlg.Close();

            dlg.KeyDown += (s, ev) =>
            {
                if (ev.KeyCode == Keys.Escape) dlg.Close();
                if (ev.KeyCode == Keys.Enter) btnConfirm.PerformClick();
            };

            dlg.Controls.AddRange(new Control[] { btnConfirm, btnCancel });
            dlg.ShowDialog(this);
        }

        // ── Full digital payment dialog (normal mode) ──────────────────────────


        // change to 0.10m, 1.00m etc. as needed

        private decimal RoundGrandTotal(decimal value)
        {
            if (_roundingIncrement <= 0) return Math.Round(value, 2);
            decimal rounded = Math.Round(value / _roundingIncrement, 0, MidpointRounding.AwayFromZero) * _roundingIncrement;
            return Math.Round(rounded, 2);
        }

        private decimal GrandTotal()
        {
            decimal gross = _cart.Sum(i => i.Price * i.Qty);
            decimal discAmt = _cart.Sum(i => i.DiscountAmt);
            decimal after = gross - discAmt;
            decimal tax = _taxAlreadyIncluded ? 0m : _cart.Sum(i => i.TaxAmt);
            decimal allocatedCharges = _cart.Sum(i => i.Charges);
            decimal fixedCharges = FixedCompanyCharges();
            decimal raw = after + tax + allocatedCharges + fixedCharges;
            return RoundGrandTotal(raw);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  MODERN INPUT STYLING
        // ══════════════════════════════════════════════════════════════════════
        private void ApplyModernStyle(TextBox tb, string placeholder, Color accent, out Panel wrapper)
        {
            Point originalPos = tb.Location;
            Size originalSize = tb.Size;
            var parent = tb.Parent;

            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = InputBg;
            tb.ForeColor = TextMuted;
            tb.Font = new Font("Segoe UI", 10.5f);
            tb.Text = placeholder;
            bool isPlaceholder = true;

            const int padH = 4, padV = 4, iconSpace = 26;
            int wrapX = originalPos.X;
            int wrapY = Math.Max(2, originalPos.Y - padV);
            int wrapW = originalSize.Width + padH * 2;
            int wrapH = originalSize.Height + (originalPos.Y - wrapY) + padV;

            var wp = new Panel
            {
                BackColor = InputBg,
                Location = new Point(wrapX, wrapY),
                Size = new Size(wrapW, wrapH),
                Cursor = Cursors.IBeam,
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            wp.Region = MakeRoundedRegion(wp.Size, 8);

            tb.Enter += (s, ev) =>
            {
                if (isPlaceholder) { isPlaceholder = false; tb.Text = ""; tb.ForeColor = TextWhite; }
                wp.Invalidate();
            };
            tb.Leave += (s, ev) =>
            {
                if (string.IsNullOrWhiteSpace(tb.Text))
                { isPlaceholder = true; tb.Text = placeholder; tb.ForeColor = TextMuted; }
                wp.Invalidate();
            };

            parent.Controls.Remove(tb);
            wp.Controls.Add(tb);
            int tbY = Math.Max(padV, (wrapH - tb.PreferredHeight) / 2);
            tb.Location = new Point(iconSpace + 4, tbY);
            tb.Width = wp.Width - iconSpace - 10;

            var icon = new Label
            {
                Text = placeholder.ToLower().Contains("search") ? "🔍"
                          : placeholder.ToLower().Contains("customer") ? "👤" : "📷",
                Font = new Font("Segoe UI Emoji", 9f),
                ForeColor = accent,
                BackColor = Color.Transparent,
                Size = new Size(iconSpace, wrapH),
                Location = new Point(4, 0),
                TextAlign = ContentAlignment.MiddleCenter
            };
            icon.Click += (s, ev) => tb.Focus();
            wp.Controls.Add(icon);

            wp.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color bc = tb.Focused ? accent : Color.FromArgb(60, 65, 80);
                float bt = tb.Focused ? 2f : 1f;
                using (var pen = new Pen(bc, bt))
                using (var path = RoundedPath(new Rectangle(1, 1, wp.Width - 3, wp.Height - 3), 8))
                    pe.Graphics.DrawPath(pen, path);
            };

            parent.Controls.Add(wp);
            wp.BringToFront();
            wrapper = wp;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  CUSTOMER DROPDOWN
        // ══════════════════════════════════════════════════════════════════════
        private void BuildCustomerDropdown()
        {
            _customerDropdown = new ListBox
            {
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(36, 40, 52),
                BorderStyle = BorderStyle.None,
                Visible = false,
                IntegralHeight = false
            };
            _customerDropdown.Click += (s, e) => SelectCustomer();
            _customerDropdown.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) SelectCustomer(); };
            this.Controls.Add(_customerDropdown);
            _customerDropdown.BringToFront();
        }

        private void RepositionDropdown()
        {
            if (_customerDropdown == null || _customerDropdown.IsDisposed) return;
            if (_customerWrapper == null || _customerWrapper.IsDisposed) return;
            if (this.IsDisposed || !this.IsHandleCreated) return;

            try
            {
                Point screenPt = _customerWrapper.PointToScreen(new Point(0, _customerWrapper.Height + 2));
                Point formPt = this.PointToClient(screenPt);
                _customerDropdown.Location = formPt;
                _customerDropdown.Width = _customerWrapper.Width;
                if (_customerDropdown.Height > 0)
                    _customerDropdown.Region = MakeRoundedRegion(
                        new Size(_customerDropdown.Width, _customerDropdown.Height), 8);
            }
            catch (ObjectDisposedException)
            {
                // Controls were torn down mid-resize (e.g. right before close) — safe to ignore.
            }
        }
        private void RepositionSearchResults()
        {
            if (_searchWrapper == null || _searchWrapper.IsDisposed) return;
            if (listSearchResults == null || listSearchResults.IsDisposed) return;
            if (this.IsDisposed || !this.IsHandleCreated) return;

            try
            {
                Point screenPt = _searchWrapper.PointToScreen(new Point(0, _searchWrapper.Height + 2));
                Point formPt = this.PointToClient(screenPt);

                int w = _searchWrapper.Width;
                int x = Math.Max(0, formPt.X);

                if (x + w > this.ClientSize.Width - 4)
                    w = this.ClientSize.Width - 4 - x;

                listSearchResults.Location = new Point(x, formPt.Y);
                listSearchResults.Width = w;
            }
            catch (ObjectDisposedException) { }
        }

        private async void TxtCustomer_TextChanged(object sender, EventArgs e)
        {
            if (_isSelecting) return;
            string q = GetRealText(txtCustomer);
            if (q.Length >= 2) await SearchCustomersAsync(q);
            else HideCustomerDropdown();
        }

        private void TxtCustomer_KeyDown(object sender, KeyEventArgs e)
        {
            if (_customerDropdown == null || !_customerDropdown.Visible) return;
            if (e.KeyCode == Keys.Down)
            {
                _customerDropdown.Focus();
                if (_customerDropdown.Items.Count > 0) _customerDropdown.SelectedIndex = 0;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape) { HideCustomerDropdown(); e.Handled = true; }
        }

        private void BindCustomerDropdown()
        {
            if (this.InvokeRequired) { this.BeginInvoke(new Action(BindCustomerDropdown)); return; }
            _customerDropdown.Items.Clear();
            foreach (var name in _customerNames) _customerDropdown.Items.Add(name);
            int dropH = Math.Min(_customerNames.Count * 24, 180);
            _customerDropdown.Height = dropH;
            RepositionDropdown();
            _customerDropdown.Region = MakeRoundedRegion(new Size(_customerDropdown.Width, dropH), 8);
            _customerDropdown.Visible = true;
            _customerDropdown.BringToFront();
        }

        private void SelectCustomer()
        {
            if (_customerDropdown == null || _customerDropdown.SelectedIndex < 0) return;
            _isSelecting = true;
            txtCustomer.Text = _customerDropdown.SelectedItem.ToString();
            txtCustomer.ForeColor = TextWhite;
            HideCustomerDropdown();
            _isSelecting = false;
            txtCustomer.Focus();
            txtCustomer.SelectionStart = txtCustomer.Text.Length;
        }

        private void HideCustomerDropdown()
        {
            if (this.InvokeRequired) { this.BeginInvoke(new Action(HideCustomerDropdown)); return; }
            if (_customerDropdown != null) _customerDropdown.Visible = false;
        }

        private string GetRealText(TextBox tb)
        {
            string t = tb.Text.Trim();
            if (t.Contains("…") || t.Contains("🔍") || t.Contains("📷") || t.Contains("👤")) return "";
            return t;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  AUTOCOMPLETE / HOT ITEMS / RECENT SALES
        // ══════════════════════════════════════════════════════════════════════
        private void BuildAutocomplete()
        {
            if (this.InvokeRequired) { this.Invoke(new Action(BuildAutocomplete)); return; }
            try
            {
                // DISABLE native Windows autocomplete — it creates the ugly black dropdown
                // We use our custom listSearchResults ListBox instead
                txtSearch.AutoCompleteMode = AutoCompleteMode.None;
                txtSearch.AutoCompleteSource = AutoCompleteSource.None;
                txtSearch.AutoCompleteCustomSource = null;
            }
            catch (Exception ex) { Debug.WriteLine("AutoComplete: " + ex.Message); }
        }


        // ══════════════════════════════════════════════════════════════════════
        private void BuildHotItems()
        {
            if (this.InvokeRequired) { this.Invoke(new Action(BuildHotItems)); return; }
            if (_catalog == null || _catalog.Count == 0) return;

            panelHotItems.SuspendLayout();

            var oldControls = panelHotItems.Controls.Cast<Control>().ToList();
            panelHotItems.Controls.Clear();
            foreach (var c in oldControls) c.Dispose();

            panelHotItems.AutoScroll = true;
            panelHotItems.Padding = new Padding(4, 4, 4, 4);
            panelHotItems.BackColor = PanelDark;

            _hotItemsTooltip?.Dispose();
            _hotItemsTooltip = new ToolTip { AutoPopDelay = 8000, InitialDelay = 400, ReshowDelay = 200, ShowAlways = true };

            var sorted = _catalog
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Where(p =>
                {
                    var (onHand, reserved) = GetStoreStock(p.ItemId);
                    return Math.Max(0m, onHand - reserved) > 0m;
                })
                .OrderByDescending(p => _salesFrequency.TryGetValue(p.Name, out int freq) ? freq : 0)
                .ThenBy(p => p.Name)
                .Take(10)
                .ToList();

            const int COLS = 4, BTN_H = 44, GAP_X = 3, GAP_Y = 3, PAD = 4;

            int availW = panelHotItems.ClientSize.Width - PAD * 2 - SystemInformation.VerticalScrollBarWidth;
            int btnW = Math.Max(50, (availW - (COLS - 1) * GAP_X) / COLS);

            int col = 0, row = 0;

            foreach (var (p, i) in sorted.Select((p, i) => (p, i)))
            {
                bool isTopSeller = _salesFrequency.TryGetValue(p.Name, out int cnt) && cnt > 0;
                string name = p.Name.Length > 22 ? p.Name[..20] + "…" : p.Name;

                Color accent = CardColorByIndex(i);

                int x = PAD + col * (btnW + GAP_X);
                int y = PAD + row * (BTN_H + GAP_Y);

                var card = new Panel
                {
                    Size = new Size(btnW, BTN_H),
                    Location = new Point(x, y),
                    BackColor = Color.FromArgb(32, 35, 44),
                    Cursor = Cursors.Hand,
                    Tag = p
                };
                card.Region = MakeRoundedRegion(card.Size, 6);

                var bar = new Panel { Size = new Size(4, BTN_H), Location = Point.Empty, BackColor = accent };
                using (var gp = new GraphicsPath())
                {
                    int r = 6;
                    gp.AddArc(0, 0, r * 2, r * 2, 180, 90);
                    gp.AddLine(r, 0, 4, 0);
                    gp.AddLine(4, 0, 4, BTN_H);
                    gp.AddLine(4, BTN_H, r, BTN_H);
                    gp.AddArc(0, BTN_H - r * 2, r * 2, r * 2, 90, 90);
                    gp.CloseFigure();
                    bar.Region = new Region(gp);
                }

                var lblName = new Label
                {
                    Text = isTopSeller ? "⭐ " + name : name,
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(220, 228, 245),
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(btnW - 8, 22),
                    Location = new Point(8, 3),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand,
                    AutoEllipsis = true
                };

                var lblPrice = new Label
                {
                    Text = FmtShort(p.Price),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    ForeColor = accent,
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(btnW - 8, 16),
                    Location = new Point(8, 24),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };

                card.Controls.Add(bar);
                card.Controls.Add(lblName);
                card.Controls.Add(lblPrice);

                void SetHover(bool on)
                {
                    card.BackColor = on ? Color.FromArgb(40, 55, 85) : PanelDark2;
                    bar.BackColor = on ? ControlPaint.Light(accent, 0.1f) : accent;
                }
                card.MouseEnter += (s, e) => SetHover(true);
                card.MouseLeave += (s, e) => SetHover(false);
                lblName.MouseEnter += (s, e) => SetHover(true);
                lblName.MouseLeave += (s, e) => SetHover(false);
                lblPrice.MouseEnter += (s, e) => SetHover(true);
                lblPrice.MouseLeave += (s, e) => SetHover(false);

                string stockInfo = "";
                try
                {
                    var (ssOnHand, ssReserved) = GetStoreStock(p.ItemId);
                    decimal ssRemaining = Math.Max(0m, ssOnHand - ssReserved);
                    if (ssOnHand > 0 || ssReserved > 0)
                    {
                        string ico = ssRemaining > 5 ? "✅" : ssRemaining > 0 ? "⚠️" : "❌";
                        stockInfo =
                            $"\n\n📦 On-Hand:   {ssOnHand:F0} units" +
                            $"\n🛒 Reserved:  {ssReserved:F0} units" +
                            $"\n{ico} Available: {ssRemaining:F0} units";
                    }
                }
                catch { }

                string barcodeInfo = !string.IsNullOrWhiteSpace(p.Barcode) ? $"\n🔖 Item ID: {p.Barcode}" : "";
                string tip = $"{p.Name}{barcodeInfo}{stockInfo}";
                _hotItemsTooltip.SetToolTip(card, tip);
                _hotItemsTooltip.SetToolTip(lblName, tip);
                _hotItemsTooltip.SetToolTip(lblPrice, tip);

                EventHandler onClick = (s, e) => HotItemBtn_Click(card, e);
                card.Click += onClick;
                lblName.Click += onClick;
                lblPrice.Click += onClick;
                bar.Click += onClick;

                panelHotItems.Controls.Add(card);

                col++;
                if (col >= COLS) { col = 0; row++; }
            }

            panelHotItems.ResumeLayout(true);
        }
        private void LoadSalesFrequency()
        {
            _salesFrequency.Clear();
            if (!System.IO.File.Exists(_dbPath)) return;
            try
            {
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();

                using var chk = new SQLiteCommand(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SOInvoiceLine';", conn);
                long exists = (long)(chk.ExecuteScalar() ?? 0L);
                if (exists == 0) return;

                using var cmd = new SQLiteCommand(@"
            SELECT ItemName, SUM(Qty) AS TotalQty
            FROM   SOInvoiceLine
            GROUP  BY ItemName
            ORDER  BY TotalQty DESC
            LIMIT  500;", conn);

                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    string name = rdr.IsDBNull(0) ? "" : Convert.ToString(rdr.GetValue(0)) ?? "";
                    int qty = rdr.IsDBNull(1) ? 0 : Convert.ToInt32(rdr.GetValue(1));
                    if (!string.IsNullOrWhiteSpace(name))
                        _salesFrequency[name] = qty;
                }
                Debug.WriteLine($"LoadSalesFrequency: {_salesFrequency.Count} items loaded.");
            }
            catch (Exception ex) { Debug.WriteLine("LoadSalesFrequency: " + ex.Message); }
        }


        private static readonly Color[] CardColors =
        {
            Color.FromArgb(37, 99, 235),  Color.FromArgb(16, 185, 129), Color.FromArgb(217, 119,  6),
            Color.FromArgb(124, 58, 237), Color.FromArgb(219,  39, 119), Color.FromArgb(20, 184, 166),
            Color.FromArgb(239, 68,  68), Color.FromArgb(34, 197,   94), Color.FromArgb(251, 146,  60),
            Color.FromArgb(99, 102, 241), Color.FromArgb(236,  72, 153), Color.FromArgb(14, 165, 233)
        };
        private Color CardColorByIndex(int i) => CardColors[i % CardColors.Length];
        //private void HotItemBtn_Click(object sender, EventArgs e) => AddToCart((Product)((Button)sender).Tag, 1);
        private async void HotItemBtn_Click(object sender, EventArgs e)
        {
            Control c = sender as Control;
            Product prod = null;
            while (c != null && prod == null)
            {
                if (c.Tag is Product p) prod = p;
                else c = c.Parent;
            }
            if (prod == null) return;

            if (prod.AvailableUOMs != null && prod.AvailableUOMs.Count > 1)
            {
                var picked = await ShowUomQtyPicker(prod);
                if (picked.HasValue)
                {
                    using (ShowBusy("Adding item…"))
                        await AddToCart(prod, picked.Value.Qty, picked.Value.UomId);
                }
            }
            else
            {
                using (ShowBusy("Adding item…"))
                    await AddToCart(prod, 1);
            }
            FocusSearchBox();
        }
        // REPLACE the existing AddToRecentSales() method entirely
        private void AddToRecentSales(string invoice, decimal amount) => _ = AddToRecentSalesAsync(invoice, amount);

        private async Task AddToRecentSalesAsync(string invoice, decimal amount)
        {
            // Update UI instantly — don't wait on disk I/O
            AppendRecentSaleRow(invoice, amount, DateTime.Now);

            // Persist off the UI thread
            await Task.Run(() =>
            {
                try { SalesRepository.SaveRecentSale(invoice, amount, _companyId); }
                catch (Exception ex) { Debug.WriteLine("AddToRecentSales save: " + ex.Message); }
            }).ConfigureAwait(true);
        }

        // NEW method — call once from SalesForm_Load after EnsureSchema
        private void LoadTodayRecentSales()
        {
            try
            {
                var rows = SalesRepository.GetTodayRecentSales(_companyId);
                // rows come back newest-first; add them oldest-first so
                // newest ends up at top after all prepends
                foreach (var (inv, total, date) in rows.AsEnumerable().Reverse())
                    AppendRecentSaleRow(inv, total, date);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadTodayRecentSales: " + ex.Message);
            }
        }

        // NEW helper — builds one row and prepends it so newest is always on top
        private void AppendRecentSaleRow(string invoice, decimal amount, DateTime saleDate)
        {
            if (panelRecentSales == null || panelRecentSales.IsDisposed) return;

            if (panelRecentSales.InvokeRequired)
            {
                panelRecentSales.BeginInvoke(
                    new Action(() => AppendRecentSaleRow(invoice, amount, saleDate)));
                return;
            }

            const int ROW_H = 28;
            const int ROW_GAP = 32;

            // Shift all existing rows down to make room at the top
            int headerOffset = 32; // leave space for any header label inside the panel
            foreach (Control c in panelRecentSales.Controls)
            {
                if (c is Panel) c.Location = new Point(c.Left, c.Top + ROW_GAP);
            }

            var rp = new Panel
            {
                Size = new Size(panelRecentSales.Width - 12, ROW_H),
                Location = new Point(4, headerOffset),
                BackColor = Color.FromArgb(42, 46, 56),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            rp.Controls.Add(new Label
            {
                Text = invoice,
                Font = new Font("Segoe UI", 8F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(130, ROW_H),
                Location = new Point(6, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });

            rp.Controls.Add(new Label
            {
                Text = saleDate.ToString("HH:mm"),
                Font = new Font("Segoe UI", 7.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(40, ROW_H),
                Location = new Point(138, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });

            rp.Controls.Add(new Label
            {
                Text = Fmt(amount),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(100, ROW_H),
                Location = new Point(180, 0),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            });

            panelRecentSales.Controls.Add(rp);
            panelRecentSales.ScrollControlIntoView(rp);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  SEARCH
        // ══════════════════════════════════════════════════════════════════════
        private void TxtSearch_TextChanged(object sender, EventArgs e)
        {
            if (_searchDebounce == null)
            {
                _searchDebounce = new System.Windows.Forms.Timer { Interval = 180 };
                _searchDebounce.Tick += (s, ev) =>
                {
                    _searchDebounce.Stop();
                    RunProductSearch(GetRealText(txtSearch));
                };
            }
            _searchDebounce.Stop();
            _searchDebounce.Start();
        }
        private void RunProductSearch(string raw)
        {
            listSearchResults.Items.Clear();

            if (string.IsNullOrEmpty(raw))
            {
                listSearchResults.Visible = false;
                return;
            }

            string q = raw.ToLower();

            // Match on Name OR Barcode/ItemID
            var matches = _catalog
                .Where(p => p.Name.ToLower().Contains(q)
                         || (!string.IsNullOrWhiteSpace(p.Barcode)
                             && p.Barcode.ToLower().Contains(q)))
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Take(50)
                .ToList();

            if (matches.Count == 0)
            {
                listSearchResults.Visible = false;
                return;
            }

            // Batch all StoreStock reads in ONE SQLite connection
            // Batch stock lookups from the live in-memory cache (same source used for
            // AddToCart / GetLiveAvailableStockAsync) instead of the stale legacy
            // StoreStock SQLite table, which is no longer kept in sync.
            var stockMap = new Dictionary<string, (decimal onH, decimal rem)>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var p in matches)
            {
                if (string.IsNullOrWhiteSpace(p.Barcode)) continue;
                var (onHand, reserved) = GetStoreStock(p.ItemId);
                stockMap[p.Barcode] = (onHand, Math.Max(0m, onHand - reserved));
            }

            // Build display strings — no ItemID suffix to keep rows narrow
            foreach (var x in matches)
            {
                string stockLabel = "";
                if (!string.IsNullOrWhiteSpace(x.Barcode)
                    && stockMap.TryGetValue(x.Barcode, out var st))
                {
                    string icon = st.rem > 5 ? "✅" : st.rem > 0 ? "⚠" : "❌";
                    stockLabel = $"  {icon} {st.rem:F0}";
                }

                listSearchResults.Items.Add(x.Name + " — " + Fmt(x.Price) + stockLabel);
            }

            // Width matches the search wrapper exactly — never wider
            int w = _searchWrapper?.Width ?? 460;
            int rows = Math.Min(matches.Count, 8);

            listSearchResults.Height = rows * listSearchResults.ItemHeight + 6;
            listSearchResults.Width = w;
            listSearchResults.Region = MakeRoundedRegion(
                new Size(listSearchResults.Width, listSearchResults.Height), 10);

            RepositionSearchResults();
            listSearchResults.Visible = true;
            listSearchResults.BringToFront();
        }

        private void TxtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down && listSearchResults.Visible && listSearchResults.Items.Count > 0)
            {
                listSearchResults.Focus();
                listSearchResults.SelectedIndex = 0;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;

                string entry = GetRealText(txtSearch).Trim();
                if (entry.Length == 0) return;

                ClearSearchBox();                       // clear immediately so the next scan starts clean
                _ = EnqueueSearchEntryAsync(entry);
            }
        }
        // ══════════════════════════════════════════════════════════════════════
        //  SEARCH / SCAN ENTRY  (Enter key + barcode scanner share this path)
        // ══════════════════════════════════════════════════════════════════════
        private readonly Queue<string> _entryQueue = new();
        private bool _processingEntries = false;

        private void FocusSearchBox()
        {
            if (txtSearch == null || txtSearch.IsDisposed || !txtSearch.Enabled) return;
            if (!txtSearch.Focused) txtSearch.Focus();
        }

        private void ClearSearchBox()
        {
            if (txtSearch == null || txtSearch.IsDisposed) return;
            listSearchResults.Visible = false;
            listSearchResults.Items.Clear();
            if (!txtSearch.Focused) txtSearch.Focus();   // Enter handler strips the placeholder
            txtSearch.Text = "";
            txtSearch.ForeColor = TextWhite;
            _searchDebounce?.Stop();
        }

        // Barcode (exact, padded, trimmed) → exact name → name starts-with → name contains → barcode contains
        private Product ResolveProductForEntry(string raw)
        {
            string code = (raw ?? "").Trim();
            if (code.Length == 0 || _catalog == null) return null;

            foreach (var key in new[] { code, code.PadLeft(13, '0'), code.TrimStart('0') })
                if (key.Length > 0 && _barcodeMap.TryGetValue(key, out var byBarcode))
                    return byBarcode;

            var byName = _catalog.FirstOrDefault(p => p.Name.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;

            return _catalog.Where(p => p.Name.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                           .OrderBy(p => p.Name.Length).FirstOrDefault()
                ?? _catalog.FirstOrDefault(p => p.Name.IndexOf(code, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? _catalog.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Barcode)
                                             && p.Barcode.IndexOf(code, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // Processes entries one at a time so rapid scans can't overlap the async stock check
        private async Task EnqueueSearchEntryAsync(string entry)
        {
            _entryQueue.Enqueue(entry);
            if (_processingEntries) return;

            _processingEntries = true;
            try
            {
                while (_entryQueue.Count > 0)
                {
                    string next = _entryQueue.Dequeue();
                    var prod = ResolveProductForEntry(next);

                    if (prod == null)
                    {
                        ShowStatus($"⛔ Product / barcode not found: {next}", false);
                        continue;
                    }

                    int before = _cart.Count;
                    await AddToCart(prod, 1).ConfigureAwait(true);
                    ShowStatus($"✓ Added: {prod.Name}", true);
                }
            }
            finally
            {
                _processingEntries = false;
                FocusSearchBox();
            }
        }

        private void listSearchResults_KeyDown(object sender, KeyEventArgs e)
        { if (e.KeyCode == Keys.Enter && listSearchResults.SelectedIndex >= 0) SelectSearchResult(); }
        private void listSearchResults_DoubleClick(object sender, EventArgs e) => SelectSearchResult();
        private void listSearchResults_Click(object sender, EventArgs e) => SelectSearchResult();

        private void SelectSearchResult()
        {
            if (listSearchResults.SelectedIndex < 0) return;
            string raw = listSearchResults.SelectedItem.ToString();
            // The item format is:  "Name — P xx.xx  ✅ 12"
            // We only want the Name part (everything before " — ")
            string name = raw.Split(new[] { " — " }, StringSplitOptions.None)[0].Trim();
            AddProductByName(name);
        }

        private async void AddProductByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return;

            var prod = ResolveProductForEntry(name);
            if (prod == null) { ShowStatus("⛔ Product not found: " + name, false); FocusSearchBox(); return; }

            ClearSearchBox();

            if (prod.AvailableUOMs != null && prod.AvailableUOMs.Count > 1)
            {
                var picked = await ShowUomQtyPicker(prod);
                if (picked.HasValue)
                {
                    using (ShowBusy("Adding item…"))
                        await AddToCart(prod, picked.Value.Qty, picked.Value.UomId);
                }
            }
            else
            {
                using (ShowBusy("Adding item…"))
                    await AddToCart(prod, 1);
            }

            FocusSearchBox();
        }


        // ══════════════════════════════════════════════════════════════════════
        //  BARCODE
        // ══════════════════════════════════════════════════════════════════════
        //private void TxtBarcode_KeyDown(object sender, KeyEventArgs e)
        //{
        //    if (e.KeyCode == Keys.Enter)
        //    {
        //        string code = GetRealText(txtBarcode);
        //        if (code.Length > 0)
        //        {
        //            ProcessBarcode(code);
        //            //txtBarcode.ForeColor = TextMuted;
        //            //txtBarcode.Text = "📷  Scan barcode…";
        //        }
        //        e.Handled = true; e.SuppressKeyPress = true;
        //    }
        //}

        private void TxtBarcode_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsLetterOrDigit(e.KeyChar) && e.KeyChar != '-')
                e.Handled = true;
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            Control active = this;
            while (active is ContainerControl cc && cc.ActiveControl != null) active = cc.ActiveControl;

            bool typingElsewhere = active is TextBoxBase
                                || active is NumericUpDown
                                || (active is ComboBox cb && cb.DroppedDown);

            if (!typingElsewhere && !char.IsControl(e.KeyChar) && txtSearch.Enabled)
            {
                txtSearch.Focus();                       // Enter handler clears placeholder text
                txtSearch.Text = e.KeyChar.ToString();
                txtSearch.SelectionStart = txtSearch.Text.Length;
                e.Handled = true;
                return;
            }
            base.OnKeyPress(e);
        }
        //protected override void OnKeyPress(KeyPressEventArgs e)
        //{
        //    if (txtSearch.Focused || txtCustomer.Focused || txtBarcode.Focused)
        //    { base.OnKeyPress(e); return; }

        //    char c = e.KeyChar;
        //    if (c == '\r' || c == '\n')
        //    {
        //        _barcodeTimer.Stop();
        //        if (_barcodeBuffer.Length > 0)
        //        {
        //            ProcessBarcode(_barcodeBuffer);
        //            txtBarcode.ForeColor = TextMuted;
        //            txtBarcode.Text = "📷  Scan barcode…";
        //            _barcodeBuffer = "";
        //        }
        //        e.Handled = true; return;
        //    }
        //    if (char.IsLetterOrDigit(c) || c == '-')
        //    {
        //        _barcodeBuffer += c;
        //        _barcodeTimer.Stop(); _barcodeTimer.Start();
        //        if (txtBarcode.ForeColor != TextWhite) txtBarcode.ForeColor = TextWhite;
        //        txtBarcode.Text = _barcodeBuffer;
        //        e.Handled = true;
        //    }
        //    base.OnKeyPress(e);
        //}

        //private void BarcodeTimer_Tick(object sender, EventArgs e)
        //{
        //    _barcodeTimer.Stop();
        //    if (_barcodeBuffer.Length > 0)
        //    {
        //        ProcessBarcode(_barcodeBuffer);
        //        _barcodeBuffer = "";
        //        txtBarcode.ForeColor = TextMuted;
        //        txtBarcode.Text = "📷  Scan barcode…";
        //    }
        //}

        private async void ProcessBarcode(string code)
        {
            if (string.IsNullOrEmpty(code)) return;
            await EnqueueSearchEntryAsync(code);
        }
        // ── UOMs already used by this item's cart lines — mirrors getUOMOptionsForItem()
        //    in the React PO screen, which excludes UOMs already used on other lines. ──
        private HashSet<int> GetUsedUomsForItem(Product prod)
        {
            return _cart
                .Where(c => c.Name.Equals(prod.Name, StringComparison.OrdinalIgnoreCase)
                         && c.Barcode == prod.Barcode)
                .Select(c => c.UOM)
                .ToHashSet();
        }
        // ── Lets the cashier pick a specific UOM (and qty) when the item has more
        //    than one available. Excludes UOMs already used in the cart for this
        //    item, and caps quantity to live on-hand stock (converted to the
        //    selected UOM's pack size). Returns null if cancelled or nothing left. ──
        private async Task<(int UomId, int Qty)?> ShowUomQtyPicker(Product prod)
        {
            var allUoms = (prod.AvailableUOMs != null && prod.AvailableUOMs.Count > 0)
                ? prod.AvailableUOMs
                : _uomMaster;

            if (allUoms == null || allUoms.Count == 0)
                return (prod.UOM > 0 ? prod.UOM : 1, 1);

            // ── Remove UOMs already used by this item's existing cart lines ──
            var usedUoms = GetUsedUomsForItem(prod);
            var availUoms = allUoms.Where(u => !usedUoms.Contains(u.UomId)).ToList();


            if (availUoms.Count == 0)
            {
                ShowStatus($"⚠ All UOM variants of {prod.Name} are already in the cart.", false);
                return null;
            }

            // ── Live available stock (base units) — same call AddToCart uses ──
            // ── Live available stock (base units) — this call is for adding a NEW
            //    UOM, so every existing cart line for this item should count. ──
            // Instant: compute from the in-memory cache. Only if there is no cached row at all,
            // fall back to a live fetch behind the spinner.
            decimal CachedAvailable()
            {
                var (onHand, reserved, found) = TryGetCachedStock(prod.ItemId, prod.Barcode);
                if (!found) return -1m;
                decimal inCart = _cart.Where(c => c.ItemId == prod.ItemId)
                                      .Sum(c => c.Qty * GetUnitsPerPackForCartItem(c));
                return Math.Max(0m, onHand - reserved - inCart - GetQueuedOfflineQtyForItem(prod.ItemId));
            }

            decimal availableBase = CachedAvailable();
            if (availableBase < 0m)
            {
                using (ShowBusy("Checking stock…"))
                    availableBase = await GetLiveAvailableStockAsync(prod.ItemId).ConfigureAwait(true);
            }

            (int UomId, int Qty)? result = null;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(380, 276),
                KeyPreview = true,
                ShowInTaskbar = false
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);

            var pnlHead = new Panel { BackColor = Color.FromArgb(42, 46, 58), Size = new Size(380, 50), Location = Point.Empty };
            pnlHead.Controls.Add(new Label
            {
                Text = "📦  " + prod.Name,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(316, 50),          // shortened to make room for the close button
                Location = new Point(14, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            var btnUomClose = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(44, 50),
                Location = new Point(336, 0),
                Cursor = Cursors.Hand
            };
            btnUomClose.FlatAppearance.BorderSize = 0;
            btnUomClose.Click += (s, ev) => dlg.Close();
            pnlHead.Controls.Add(btnUomClose);
            dlg.Controls.Add(pnlHead);

            dlg.Controls.Add(new Label
            {
                Text = "Select UOM",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 62)
            });

            var cmbUom = new ComboBox
            {
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(340, 32),
                Location = new Point(20, 84)
            };
            foreach (var u in availUoms) cmbUom.Items.Add(u.UomDescription);
            dlg.Controls.Add(cmbUom);

            dlg.Controls.Add(new Label
            {
                Text = "Quantity",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 126)
            });

            var nudQty = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 9999,   // recalculated per UOM below
                Value = 1,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                Size = new Size(340, 32),
                Location = new Point(20, 148)
            };
            dlg.Controls.Add(nudQty);

            var lblStockHint = new Label
            {
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(340, 18),
                Location = new Point(20, 184),
                TextAlign = ContentAlignment.MiddleLeft
            };
            dlg.Controls.Add(lblStockHint);

            var lblReduceHint = new Label
            {
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = AccOrange,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(340, 18),
                Location = new Point(20, 202),
                TextAlign = ContentAlignment.MiddleLeft
            };
            dlg.Controls.Add(lblReduceHint);

            var btnAdd = new Button
            {
                Text = "✓  Add to Cart",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccGreen,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(340, 38),
                Location = new Point(20, 224),
                Cursor = Cursors.Hand
            };
            btnAdd.FlatAppearance.BorderSize = 0;
            btnAdd.Region = MakeRoundedRegion(btnAdd.Size, 8);

            void RefreshReduceHint()
            {
                if (cmbUom.SelectedIndex < 0) return;
                var chosen = availUoms[cmbUom.SelectedIndex];
                decimal unitsPerPack = chosen.UnitsPerPack > 0 ? chosen.UnitsPerPack : 1m;
                decimal qty = nudQty.Value;
                decimal reduceBy = qty * unitsPerPack;

                lblReduceHint.Text = $"📉 Will reduce stock by {reduceBy:F0} unit(s)  ({qty:F0} × {chosen.UomDescription})";
            }
            // ── Recompute max allowed qty whenever the UOM changes — max = floor(available / unitsPerPack) ──
            void RefreshMaxForSelectedUom()
            {
                if (cmbUom.SelectedIndex < 0) return;
                var chosen = availUoms[cmbUom.SelectedIndex];
                decimal unitsPerPack = chosen.UnitsPerPack > 0 ? chosen.UnitsPerPack : 1m;
                decimal maxQty = Math.Floor(availableBase / unitsPerPack);

                if (POSAPP.Printer.StockSettings.AllowOutOfStockSale)
                {
                    nudQty.Maximum = 9999;
                    nudQty.Value = 1;
                    btnAdd.Enabled = true;
                    lblStockHint.Text = $"Available: {availableBase:F0} unit(s) on hand ({maxQty:F0} × {chosen.UomDescription})";
                    lblStockHint.ForeColor = TextMuted;
                    return;
                }

                if (maxQty < 1)
                {
                    nudQty.Maximum = 1;
                    nudQty.Value = 1;
                    nudQty.Enabled = false;
                    btnAdd.Enabled = false;
                    lblStockHint.Text = $"⛔ Out of stock ({chosen.UomDescription}) — enable in Settings";
                    lblStockHint.ForeColor = AccRed;
                }
                else
                {
                    nudQty.Enabled = true;
                    nudQty.Maximum = maxQty;
                    if (nudQty.Value > maxQty) nudQty.Value = maxQty;
                    btnAdd.Enabled = true;
                    lblStockHint.Text = $"Max: {maxQty:F0} × {chosen.UomDescription} ({availableBase:F0} unit(s) available)";
                    lblStockHint.ForeColor = TextMuted;
                }
                RefreshReduceHint();
            }

            cmbUom.SelectedIndexChanged += (s, e) => RefreshMaxForSelectedUom();
            nudQty.ValueChanged += (s, e) => RefreshReduceHint();

            // ── NEW: live update while typing, before the value commits ──
            nudQty.TextChanged += (s, e) =>
            {
                if (cmbUom.SelectedIndex < 0) return;   // guard — nothing chosen yet
                if (decimal.TryParse(nudQty.Text, out decimal typed))
                {
                    var chosen = availUoms[cmbUom.SelectedIndex];
                    decimal unitsPerPack = chosen.UnitsPerPack > 0 ? chosen.UnitsPerPack : 1m;
                    lblReduceHint.Text = $"📉 Will reduce stock by {typed * unitsPerPack:F0} unit(s)  ({typed:F0} × {chosen.UomDescription})";
                }
            };
            cmbUom.SelectedIndex = 0; // triggers RefreshMaxForSelectedUom via event

            btnAdd.Click += (s, e) =>
            {
                // Don't trust nudQty.Value blindly — if Enter triggered this via
                // dlg.KeyDown without the control losing focus, Value can be stale
                // while the displayed Text shows an unvalidated number.
                decimal typedQty = decimal.TryParse(nudQty.Text, out decimal parsed) ? parsed : nudQty.Value;

                if (typedQty > nudQty.Maximum) typedQty = nudQty.Maximum;
                if (typedQty < nudQty.Minimum) typedQty = nudQty.Minimum;
                nudQty.Value = typedQty;  // commit clamped value back into the control

                if (typedQty <= 0 || !btnAdd.Enabled) return;

                var chosen = availUoms[cmbUom.SelectedIndex];
                result = (chosen.UomId, (int)typedQty);
                dlg.Close();
            };

            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; if (btnAdd.Enabled) btnAdd.PerformClick(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };

            dlg.Controls.Add(btnAdd);

            dlg.Shown += async (s, e) =>
            {
                cmbUom.Focus();

                // Background refresh with authoritative stock; the dialog is already on screen.
                try
                {
                    decimal live = await GetLiveAvailableStockAsync(prod.ItemId).ConfigureAwait(true);
                    if (!dlg.IsDisposed && live != availableBase)
                    {
                        availableBase = live;
                        RefreshMaxForSelectedUom();       // re-clamps qty / updates hint
                    }
                }
                catch (Exception ex) { Debug.WriteLine("UOM live stock refresh: " + ex.Message); }
            };

            dlg.ShowDialog(this);
            return result; 
        }

        private const string OOS_HINT =
    "To sell anyway, enable \"Allow selling items even when out of stock\" in Settings → Printer Settings.";

        // Shows an out-of-stock message with a longer-lasting toast so the hint can be read.
        private void ShowOutOfStock(string message)
        {
            string full = $"⛔ {message}\n{OOS_HINT}";

            if (lblStatus != null && !lblStatus.IsDisposed)
            {
                lblStatus.Text = $"⛔ {message} — enable in Settings → Printer Settings.";
                lblStatus.ForeColor = AccRed;
            }
            ShowToast(full, isError: true, durationMs: 6000);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  CART
        // ══════════════════════════════════════════════════════════════════════
        private async Task AddToCart(Product prod, int qty, int? uomId = null)
        {
            if (_isPendingInvoiceMode)
            {
                ShowStatus("⛔ Payment only — cannot add items to a pending invoice.", false);
                return;
            }

            bool cartWasEmpty = _cart.Count == 0;   // ← NEW: capture before mutating cart

            var availUoms = (prod.AvailableUOMs != null && prod.AvailableUOMs.Count > 0)
                ? prod.AvailableUOMs
                : _uomMaster;

            int resolvedUom = (uomId.HasValue && availUoms.Any(u => u.UomId == uomId.Value))
                ? uomId.Value
                : (availUoms.Count > 0 ? availUoms[0].UomId : (prod.UOM > 0 ? prod.UOM : 1));

            decimal unitsPerPack = availUoms.FirstOrDefault(u => u.UomId == resolvedUom)?.UnitsPerPack ?? 1m;
            if (unitsPerPack <= 0) unitsPerPack = 1m;

            var ex = _cart.Find(c => c.Name == prod.Name
                                   && c.UOM == resolvedUom
                                   && c.Barcode == prod.Barcode);
            decimal currentQtyInCart = ex?.Qty ?? 0m;
            decimal requestedTotalQty = currentQtyInCart + qty;
            decimal requestedTotalBaseQty = requestedTotalQty * unitsPerPack;
            decimal available = await GetLiveAvailableStockAsync(
                prod.ItemId, excludeCartItemName: prod.Name, excludeUom: resolvedUom).ConfigureAwait(true);

            if (!POSAPP.Printer.StockSettings.AllowOutOfStockSale && requestedTotalBaseQty > available)
            {
                if (available <= 0)
                {
                    ShowOutOfStock($"{prod.Name} is out of stock.");
                    return;
                }

                decimal maxPackQty = Math.Floor(available / unitsPerPack);
                if (maxPackQty <= currentQtyInCart)
                {
                    ShowOutOfStock($"{prod.Name} — no more stock available for this UOM.");
                    return;
                }

                string uomName = availUoms.FirstOrDefault(u => u.UomId == resolvedUom)?.UomDescription ?? "";
                ShowStatus($"⚠ Only {maxPackQty:F0} × {uomName} of {prod.Name} available — added max allowed.", false);
                requestedTotalQty = maxPackQty;
                qty = (int)(maxPackQty - currentQtyInCart);
                if (qty <= 0) return;
            }

            var defaultTax = _taxMaster.FirstOrDefault(t => t.TaxId == prod.SalesTaxID);
            if (ex != null) ex.Qty = requestedTotalQty;
            else _cart.Add(new CartItem
            {
                Name = prod.Name,
                ItemId = prod.ItemId,
                OriginalPrice = prod.Price,
                Price = availUoms.FirstOrDefault(u => u.UomId == resolvedUom)?.RetailPrice > 0
                    ? availUoms.First(u => u.UomId == resolvedUom).RetailPrice
                    : prod.Price,
                Qty = requestedTotalQty,
                DiscountPct = _defaultDiscountPct,
                Barcode = prod.Barcode,
                UOM = resolvedUom,
                UOMName = availUoms.FirstOrDefault(u => u.UomId == resolvedUom)?.UomDescription ?? "",
                AvailableUOMs = availUoms,
                   TaxId = defaultTax?.TaxId ?? 0,
                TaxCode = defaultTax?.TaxCode ?? "",
                TaxPercentage = defaultTax?.TaxPercentage ?? 0m
            });

            RefreshAfterCartChange();


            // NEW: warn immediately when the cashier starts a sale with low float
            if (cartWasEmpty && ShiftState.IsOpen && ShiftState.CurrentFloat < 50)
                ShowStatus($"⚠ Float low: {Fmt(ShiftState.CurrentFloat)} — open Float Entry (F8).", false);
        }   // ← end of AddToCart — the float check above must be inside this closing brace

        private void RefreshCart()
        {
            if (panelCartItems == null) return;
            panelCartItems.SuspendLayout();
            panelCartItems.Controls.Clear();
            int y = 0;
            for (int i = 0; i < _cart.Count; i++)
            {
                panelCartItems.Controls.Add(BuildCartRow(_cart[i], y, i % 2 == 0));
                y += 70;
            }
            panelCartItems.ResumeLayout();
        }

        private void BuildGrandTotalBigLabel()
        {
            if (lblGrandTotalBig != null) return; // already built

            lblGrandTotalBig = new Label
            {
                Text = Fmt(GrandTotal()),
                Font = new Font("Segoe UI", 22F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Size = new Size(panelCartItems.Width, 50),
                Location = new Point(0, -54)   // sits just above the cart panel
            };

            // Place it in the same parent as panelCartItems, right above it
            var parent = panelCartItems.Parent;
            parent.Controls.Add(lblGrandTotalBig);
            lblGrandTotalBig.Location = new Point(panelCartItems.Left, panelCartItems.Top - 54);
            lblGrandTotalBig.Width = panelCartItems.Width;
            lblGrandTotalBig.BringToFront();
        }

        private Panel BuildCartRow(CartItem item, int yOffset, bool alt)
        {
            const int ROW_H = 50;
            var row = new Panel
            {
                MinimumSize = new Size(360, ROW_H),
                Size = new Size(Math.Max(360, panelCartItems.ClientSize.Width - 4), ROW_H),
                Location = new Point(2, yOffset),
                BackColor = alt ? PanelDark2 : PanelDark3,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
                Cursor = Cursors.Hand
            };

            var badge = new Label
            {
                Text = (_cart.IndexOf(item) + 1).ToString(),
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(50, 55, 70),
                Size = new Size(22, 22),
                Location = new Point(6, (ROW_H - 22) / 2),
                TextAlign = ContentAlignment.MiddleCenter
            };
            badge.Region = MakeRoundedRegion(badge.Size, 5);

            string discText = item.DiscountPct > 0 ? $"  {item.DiscountPct:F0}% off" : "";
            string chgText = item.Charges > 0 ? $"  +{Fmt(item.Charges)} chg" : "";

            var lblName = new Label { Text = item.Name, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), ForeColor = TextWhite, BackColor = Color.Transparent, AutoSize = false, Size = new Size(160, ROW_H), Location = new Point(34, 0), TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };

            var lblPrice = new Label
            {
                Name = "lblCartPrice",
                Text = $"{_currencySymbol} {item.Price:F2}{discText}{chgText}",
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 8F),
                ForeColor = item.Charges > 0 ? AccOrange : (item.DiscountPct > 0 ? AccCyan : TextMuted),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(120, ROW_H),
                Location = new Point(34, 14),
                TextAlign = ContentAlignment.BottomLeft,
                Cursor = Cursors.Hand,
                Tag = "price"
            };

            var lblTotal = new Label
            {
                Name = "lblRowTotal",
                Text = Fmt(item.NetWithCharges),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(80, ROW_H),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Tag = "total"
            };

            var btnMinus = MakeSmallBtn("−", Point.Empty, AccRed);
            var lblQty = new Label { Name = "lblQty", Text = item.Qty.ToString(), Font = new Font("Segoe UI", 10F, FontStyle.Bold), ForeColor = TextWhite, BackColor = Color.Transparent, Size = new Size(50, 26), TextAlign = ContentAlignment.MiddleCenter, Tag = "qty" };
            var btnPlus = MakeSmallBtn("+", Point.Empty, AccGreen);
            btnMinus.Tag = "minus"; btnPlus.Tag = "plus";
            btnMinus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnPlus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblQty.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            var captured = item;
            btnMinus.Click += (s, e) =>
            {
                if (captured.Qty > 1) ShowQtyReduceAuthDialog(captured);
                else ShowDeleteAuthDialog(captured);
            };
            btnPlus.Click += async (s, e) =>
            {

                decimal unitsPerPack = GetUnitsPerPackForCartItem(captured);
                decimal available = await GetLiveAvailableStockAsync(
                    captured.ItemId, excludeCartItemName: captured.Name, excludeUom: captured.UOM).ConfigureAwait(true);
                if (!POSAPP.Printer.StockSettings.AllowOutOfStockSale && (captured.Qty + 1) * unitsPerPack > available)
                {
                    decimal maxPackQty = Math.Floor(available / unitsPerPack);
                    ShowOutOfStock(maxPackQty <= 0
                        ? $"{captured.Name} is out of stock."
                        : $"Cannot exceed available stock for {captured.Name} (max {maxPackQty:F0} × {captured.UOMName}).");
                    return;
                }
                captured.Qty++;
                RefreshAfterCartChange();      // ← was RefreshCart(); UpdateTotals();
            };

            EventHandler openPopup = (s, e) => ShowCartItemDialog(captured);
            row.Click += openPopup; badge.Click += openPopup;
            lblName.Click += openPopup; lblPrice.Click += openPopup; lblTotal.Click += openPopup;

            row.Controls.AddRange(new Control[] { badge, lblName, lblPrice, lblTotal, btnMinus, lblQty, btnPlus });
            row.HandleCreated += (s, e) => { if (s is Panel p) LayoutCartRowRight(p); };
            row.Resize += (s, e) => { if (s is Panel p) LayoutCartRowRight(p); };
            return row;
        }
        // Call after ANY cart change (qty, add, delete, discount) so allocated charges never go stale.
        private void RefreshAfterCartChange()
        {
            if (_chargesAllocated && _charges.Count > 0)
                AllocateChargesCore();          // recalculates, then RefreshCart + UpdateTotals itself
            else
            {
                RefreshCart();
                UpdateTotals();
            }
        }

        // REPLACE the entire LayoutCartRowRight method:
        private static void LayoutCartRowRight(Panel row)
        {
            const int ROW_H = 50;
            const int MARGIN = 6;
            const int BTN_W = 24;
            const int BTN_H = 24;
            const int QTY_W = 56;
            const int GAP = 4;
            const int TOTAL_W = 118;
            const int LEFT_TEXT_X = 34;
            const int LEFT_GAP = 8;

            int w = Math.Max(row.Width, row.MinimumSize.Width);
            int btnY = (ROW_H - BTN_H) / 2;

            int xPlus = w - MARGIN - BTN_W;
            int xQty = xPlus - GAP - QTY_W;
            int xMinus = xQty - GAP - BTN_W;
            int xTotal = xMinus - GAP - TOTAL_W;
            int textWidth = Math.Max(80, xTotal - LEFT_TEXT_X - LEFT_GAP);
            int nameHeight = 28;

            foreach (Control c in row.Controls)
            {
                string tag = c.Tag?.ToString() ?? "";
                string name = c.Name ?? "";

                if (tag == "minus" || name == "")
                {
                    if (tag == "minus") c.SetBounds(xMinus, btnY, BTN_W, BTN_H);
                }

                switch (tag)
                {
                    case "minus": c.SetBounds(xMinus, btnY, BTN_W, BTN_H); break;
                    case "qty": c.SetBounds(xQty, btnY, QTY_W, BTN_H); break;
                    case "plus": c.SetBounds(xPlus, btnY, BTN_W, BTN_H); break;
                    case "total": c.SetBounds(xTotal, 0, TOTAL_W, ROW_H); break;
                }

                // Belt-and-suspenders: catch controls that rely on Name instead of Tag
                if (name == "lblRowTotal") c.SetBounds(xTotal, 0, TOTAL_W, ROW_H);
                if (name == "lblQty") c.SetBounds(xQty, btnY, QTY_W, BTN_H);
                if (name == "lblCartPrice") c.SetBounds(LEFT_TEXT_X, 26, textWidth, 18);
                if (c is Label lbl && name == "" && c.Tag == null && c.Left >= LEFT_TEXT_X)
                    lbl.SetBounds(LEFT_TEXT_X, 0, textWidth, nameHeight);
            }
        }

        private async Task<string> GetCurrentUserRoleAsync()
        {
            try
            {
                int userId = CurrentUser.UserInfo.UserID;

                var api = new ApiService();
                string json = await api.GetAsync($"api/POSPermission/user-role?userId={userId}")
                    .ConfigureAwait(true);

                if (!string.IsNullOrEmpty(json))
                {
                    var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var result = JsonSerializer.Deserialize<ApiResponse<string>>(json, opts);
                    if (result?.IsSuccess == true && !string.IsNullOrWhiteSpace(result.Data))
                    {
                        string role = result.Data.Trim();
                        Debug.WriteLine($"GetCurrentUserRoleAsync: found role = '{role}'");
                        return role;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetCurrentUserRoleAsync: " + ex.Message);
            }
            return "Cashier";
        }

        // ══════════════════════════════════════════════════════════════════════
        //  CANCEL SALE — WITH TIERED AUTH
        // ══════════════════════════════════════════════════════════════════════
        private void btnCancelSale_Click(object sender, EventArgs e)
        {
            if (_cart.Count == 0)
            {
                if (_lastReceiptData != null && !_lastSaleWasPrinted)
                    ShowReprintDialog();
                return;
            }

            ShowCancelAuthDialog();
        }

        private async void ShowCancelAuthDialog()
        {
            string currentUserRole = await GetCurrentUserRoleAsync().ConfigureAwait(true);
            bool isCashier = string.IsNullOrEmpty(currentUserRole)
                             || currentUserRole.Equals("Cashier", StringComparison.OrdinalIgnoreCase);

            string requiredRoleDisplay = isCashier ? "Supervisor or Store Manager" : "Store Manager";

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(420, 340),
                KeyPreview = true,
                ShowInTaskbar = false
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);

            var pnlHead = new Panel
            {
                BackColor = Color.FromArgb(55, 22, 22),
                Size = new Size(420, 50),
                Location = Point.Empty
            };
            pnlHead.Controls.Add(new Label
            {
                Text = $"🔒  {requiredRoleDisplay} Authorisation — Cancel Sale",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(400, 50),
                Location = new Point(10, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });

            decimal grand = GrandTotal();
            decimal lineCount = _cart.Sum(i => i.Qty);

            var lblSummary = new Label
            {
                Text = $"Cancelling {lineCount} item(s) — {Fmt(grand)} total",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = AccRed,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 62),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblRoleBadge = new Label
            {
                Text = $"⚠  Requires: {requiredRoleDisplay}",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = AccOrange,
                BackColor = Color.FromArgb(50, 38, 18),
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 88),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 0, 0)
            };

            var lblUser = new Label
            {
                Text = "Username",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 122)
            };
            var txtUser = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 142)
            };
            var lblPass = new Label
            {
                Text = "Password",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 182)
            };
            var txtPass = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 202),
                UseSystemPasswordChar = true
            };
            var lblAuthStatus = new Label
            {
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = AccRed,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 20),
                Location = new Point(20, 242)
            };

            var btnAuth = new Button
            {
                Text = "✓  Authorise & Cancel Sale",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccRed,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(220, 40),
                Location = new Point(20, 270),
                Cursor = Cursors.Hand
            };
            btnAuth.FlatAppearance.BorderSize = 0;
            btnAuth.Region = MakeRoundedRegion(btnAuth.Size, 8);

            var btnClose = new Button
            {
                Text = "Back",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(150, 40),
                Location = new Point(250, 270),
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Region = MakeRoundedRegion(btnClose.Size, 8);
            btnClose.Click += (s, e) => dlg.Close();

            async void DoAuth()
            {
                string username = txtUser.Text.Trim();
                string password = txtPass.Text;

                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                {
                    lblAuthStatus.Text = "Username and password are required.";
                    lblAuthStatus.ForeColor = AccRed;
                    return;
                }

                btnAuth.Enabled = false;
                lblAuthStatus.ForeColor = TextMuted;
                lblAuthStatus.Text = "Verifying…";

                try
                {
                    bool authorized = false;
                    string role = "";

                    try
                    {
                        var api = new ApiService();
                        string json = await api.GetAsync(
                            $"api/POSPermission/authorize-price-override?username={username}&password={password}")
                            .ConfigureAwait(true);

                        if (!string.IsNullOrEmpty(json))
                        {
                            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                            using var doc = JsonDocument.Parse(json);
                            var dataKind = doc.RootElement.GetProperty("data").ValueKind;

                            if (dataKind == JsonValueKind.Object)
                            {
                                var resultWithRole = JsonSerializer.Deserialize<ApiResponse<AuthRoleDto>>(json, opts);
                                if (resultWithRole?.IsSuccess == true && resultWithRole.Data != null
                                    && !string.IsNullOrWhiteSpace(resultWithRole.Data.Role))
                                {
                                    authorized = true;
                                    role = resultWithRole.Data.Role.Trim();
                                }
                            }
                            else if (dataKind == JsonValueKind.True || dataKind == JsonValueKind.False)
                            {
                                var resultBool = JsonSerializer.Deserialize<ApiResponse<bool>>(json, opts);
                                if (resultBool?.IsSuccess == true && resultBool.Data)
                                    authorized = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("API Auth: " + ex.Message);
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Could not reach server. Check connection.";
                        return;
                    }

                    // If API authorized but didn't return a role, look it up via API
                    if (authorized && string.IsNullOrWhiteSpace(role))
                    {
                        role = await GetRoleFromApiAsync(username).ConfigureAwait(true);
                    }

                    Debug.WriteLine($"DoAuth final: authorized={authorized}, role='{role}'");

                    if (!authorized)
                    {
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Invalid username or password.";
                        return;
                    }

                    bool isSupervisor = role.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);
                    bool isStoreManager = role.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                                       || role.Equals("Store Manager", StringComparison.OrdinalIgnoreCase);

                    bool hasPermission;
                    if (isCashier)
                    {
                        hasPermission = isSupervisor || isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = $"⛔  Role '{role}' cannot authorise this action.";
                            return;
                        }
                    }
                    else
                    {
                        hasPermission = isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = isSupervisor
                                ? "⛔  Supervisors need Store Manager approval."
                                : $"⛔  Role '{role}' cannot authorise this action.";
                            return;
                        }
                    }

                    lblAuthStatus.ForeColor = TextGreen;
                    lblAuthStatus.Text = $"✓  Authorised as {role}";
                    await Task.Delay(500);
                    dlg.Close();

                    ShowStatus($"✓ Authorised by {username} ({role}).", true);
                    _cart.Clear();
                    RefreshCart();
                    UpdateTotals();      // ← ADD
                }
                catch (Exception ex)
                {
                    lblAuthStatus.ForeColor = AccRed;
                    lblAuthStatus.Text = "Error: " + ex.Message;
                }
                finally { btnAuth.Enabled = true; }
            }

            btnAuth.Click += (s, e) => DoAuth();
            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; DoAuth(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };
            dlg.Controls.AddRange(new Control[]
            {
        pnlHead, lblSummary, lblRoleBadge,
        lblUser, txtUser, lblPass, txtPass,
        lblAuthStatus, btnAuth, btnClose
            });
            dlg.Shown += (s, e) => txtUser.Focus();
            dlg.ShowDialog(this);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  DELETE ITEM — WITH TIERED AUTH
        // ══════════════════════════════════════════════════════════════════════
        private async void ShowDeleteAuthDialog(CartItem item)
        {
            string currentUserRole = await GetCurrentUserRoleAsync().ConfigureAwait(true);
            bool isCashier = string.IsNullOrEmpty(currentUserRole)
                             || currentUserRole.Equals("Cashier", StringComparison.OrdinalIgnoreCase)
                             || (!currentUserRole.Equals("Supervisor", StringComparison.OrdinalIgnoreCase)
                              && !currentUserRole.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                              && !currentUserRole.Equals("Store Manager", StringComparison.OrdinalIgnoreCase));

            string requiredRoleDisplay = isCashier ? "Supervisor or Store Manager" : "Store Manager";

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(420, 340),
                KeyPreview = true,
                ShowInTaskbar = false
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);

            var pnlHead = new Panel
            {
                BackColor = Color.FromArgb(42, 46, 58),
                Size = new Size(420, 50),
                Location = Point.Empty
            };
            pnlHead.Controls.Add(new Label
            {
                Text = $"🔒  {requiredRoleDisplay} Authorisation Required",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(400, 50),
                Location = new Point(10, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });

            var lblItem = new Label
            {
                Text = $"Removing: {item.Name}  ×{item.Qty}",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 62),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblRoleBadge = new Label
            {
                Text = $"⚠  Requires: {requiredRoleDisplay}",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = AccOrange,
                BackColor = Color.FromArgb(50, 38, 18),
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 88),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 0, 0)
            };

            var lblUser = new Label
            {
                Text = "Username",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 122)
            };
            var txtUser = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 142)
            };
            var lblPass = new Label
            {
                Text = "Password",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 182)
            };
            var txtPass = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 202),
                UseSystemPasswordChar = true
            };
            var lblAuthStatus = new Label
            {
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = AccRed,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 20),
                Location = new Point(20, 242)
            };

            var btnAuth = new Button
            {
                Text = "✓  Authorise & Remove",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccRed,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(220, 40),
                Location = new Point(20, 270),
                Cursor = Cursors.Hand
            };
            btnAuth.FlatAppearance.BorderSize = 0;
            btnAuth.Region = MakeRoundedRegion(btnAuth.Size, 8);

            var btnCancel = new Button
            {
                Text = "Cancel",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(150, 40),
                Location = new Point(250, 270),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Region = MakeRoundedRegion(btnCancel.Size, 8);
            btnCancel.Click += (s, e) => dlg.Close();

            async void DoAuth()
            {
                string username = txtUser.Text.Trim();
                string password = txtPass.Text;

                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                {
                    lblAuthStatus.Text = "Username and password are required.";
                    lblAuthStatus.ForeColor = AccRed;
                    return;
                }

                btnAuth.Enabled = false;
                lblAuthStatus.ForeColor = TextMuted;
                lblAuthStatus.Text = "Verifying…";

                try
                {
                    bool authorized = false;
                    bool hasPermission = false;
                    string role = "";

                    try
                    {
                        var api = new ApiService();
                        string json = await api.GetAsync(
                            $"api/POSPermission/authorize-price-override?username={username}&password={password}")
                            .ConfigureAwait(true);

                        if (!string.IsNullOrEmpty(json))
                        {
                            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                            using var doc = JsonDocument.Parse(json);
                            var dataKind = doc.RootElement.GetProperty("data").ValueKind;

                            if (dataKind == JsonValueKind.Object)
                            {
                                var resultWithRole = JsonSerializer.Deserialize<ApiResponse<AuthRoleDto>>(json, opts);
                                if (resultWithRole?.IsSuccess == true && resultWithRole.Data != null
                                    && !string.IsNullOrWhiteSpace(resultWithRole.Data.Role))
                                {
                                    authorized = true;
                                    role = resultWithRole.Data.Role.Trim();
                                }
                            }
                            else if (dataKind == JsonValueKind.True || dataKind == JsonValueKind.False)
                            {
                                var resultBool = JsonSerializer.Deserialize<ApiResponse<bool>>(json, opts);
                                if (resultBool?.IsSuccess == true && resultBool.Data)
                                    authorized = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("API Auth: " + ex.Message);
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Could not reach server. Check connection.";
                        return;
                    }

                    if (authorized && string.IsNullOrWhiteSpace(role))
                    {
                        role = await GetRoleFromApiAsync(username).ConfigureAwait(true);
                    }

                    if (!authorized)
                    {
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Invalid username or password.";
                        return;
                    }

                    bool isSupervisor = role.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);
                    bool isStoreManager = role.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                                       || role.Equals("Store Manager", StringComparison.OrdinalIgnoreCase);

                    
                    if (isCashier)
                    {
                        hasPermission = isSupervisor || isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = $"⛔  Role '{role}' cannot authorise item removal.";
                            return;
                        }
                    }
                    else
                    {
                        hasPermission = isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = isSupervisor
                                ? "⛔  Supervisors need Store Manager approval to remove items."
                                : $"⛔  Role '{role}' cannot authorise this removal.";
                            return;
                        }
                    }

                    lblAuthStatus.ForeColor = TextGreen;
                    lblAuthStatus.Text = $"✓  Authorised as {role}";
                    await Task.Delay(500);
                    dlg.Close();

                    _cart.Remove(item);
                    RefreshAfterCartChange();
                    ShowStatus($"✓ Item removed — authorised by {username} ({role}).", true);
                }
                catch (Exception ex)
                {
                    lblAuthStatus.ForeColor = AccRed;
                    lblAuthStatus.Text = "Error: " + ex.Message;
                }
                finally { btnAuth.Enabled = true; }
            }

            btnAuth.Click += (s, e) => DoAuth();
            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; DoAuth(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };
            dlg.Controls.AddRange(new Control[]
            {
        pnlHead, lblItem, lblRoleBadge,
        lblUser, txtUser, lblPass, txtPass,
        lblAuthStatus, btnAuth, btnCancel
            });
            dlg.Shown += (s, e) => txtUser.Focus();
            dlg.ShowDialog(this);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  QUANTITY REDUCE — WITH TIERED AUTH (fires on every − click, not just
        //  when the item would be fully removed)
        // ══════════════════════════════════════════════════════════════════════
        private async void ShowQtyReduceAuthDialog(CartItem item)
        {
            string currentUserRole = await GetCurrentUserRoleAsync().ConfigureAwait(true);
            bool isCashier = string.IsNullOrEmpty(currentUserRole)
                             || currentUserRole.Equals("Cashier", StringComparison.OrdinalIgnoreCase)
                             || (!currentUserRole.Equals("Supervisor", StringComparison.OrdinalIgnoreCase)
                              && !currentUserRole.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                              && !currentUserRole.Equals("Store Manager", StringComparison.OrdinalIgnoreCase));

            string requiredRoleDisplay = isCashier ? "Supervisor or Store Manager" : "Store Manager";

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(420, 340),
                KeyPreview = true,
                ShowInTaskbar = false
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);

            var pnlHead = new Panel
            {
                BackColor = Color.FromArgb(42, 46, 58),
                Size = new Size(420, 50),
                Location = Point.Empty
            };
            pnlHead.Controls.Add(new Label
            {
                Text = $"🔒  {requiredRoleDisplay} Authorisation Required",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(400, 50),
                Location = new Point(10, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });

            var lblItem = new Label
            {
                Text = $"Reducing: {item.Name}   {item.Qty} → {item.Qty - 1}",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 62),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var lblRoleBadge = new Label
            {
                Text = $"⚠  Requires: {requiredRoleDisplay}",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = AccOrange,
                BackColor = Color.FromArgb(50, 38, 18),
                AutoSize = false,
                Size = new Size(380, 24),
                Location = new Point(20, 88),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 0, 0)
            };

            var lblUser = new Label
            {
                Text = "Username",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 122)
            };
            var txtUser = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 142)
            };
            var lblPass = new Label
            {
                Text = "Password",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 182)
            };
            var txtPass = new TextBox
            {
                Font = new Font("Segoe UI", 10.5F),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(380, 30),
                Location = new Point(20, 202),
                UseSystemPasswordChar = true
            };
            var lblAuthStatus = new Label
            {
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = AccRed,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(380, 20),
                Location = new Point(20, 242)
            };

            var btnAuth = new Button
            {
                Text = "✓  Authorise & Reduce",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccRed,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(220, 40),
                Location = new Point(20, 270),
                Cursor = Cursors.Hand
            };
            btnAuth.FlatAppearance.BorderSize = 0;
            btnAuth.Region = MakeRoundedRegion(btnAuth.Size, 8);

            var btnCancel = new Button
            {
                Text = "Cancel",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(150, 40),
                Location = new Point(250, 270),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Region = MakeRoundedRegion(btnCancel.Size, 8);
            btnCancel.Click += (s, e) => dlg.Close();

            async void DoAuth()
            {
                string username = txtUser.Text.Trim();
                string password = txtPass.Text;

                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                {
                    lblAuthStatus.Text = "Username and password are required.";
                    lblAuthStatus.ForeColor = AccRed;
                    return;
                }

                btnAuth.Enabled = false;
                lblAuthStatus.ForeColor = TextMuted;
                lblAuthStatus.Text = "Verifying…";

                try
                {
                    bool authorized = false;
                    bool hasPermission = false;
                    string role = "";

                    try
                    {
                        var api = new ApiService();
                        string json = await api.GetAsync(
                            $"api/POSPermission/authorize-price-override?username={username}&password={password}")
                            .ConfigureAwait(true);

                        if (!string.IsNullOrEmpty(json))
                        {
                            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                            using var doc = JsonDocument.Parse(json);
                            var dataKind = doc.RootElement.GetProperty("data").ValueKind;

                            if (dataKind == JsonValueKind.Object)
                            {
                                var resultWithRole = JsonSerializer.Deserialize<ApiResponse<AuthRoleDto>>(json, opts);
                                if (resultWithRole?.IsSuccess == true && resultWithRole.Data != null
                                    && !string.IsNullOrWhiteSpace(resultWithRole.Data.Role))
                                {
                                    authorized = true;
                                    role = resultWithRole.Data.Role.Trim();
                                }
                            }
                            else if (dataKind == JsonValueKind.True || dataKind == JsonValueKind.False)
                            {
                                var resultBool = JsonSerializer.Deserialize<ApiResponse<bool>>(json, opts);
                                if (resultBool?.IsSuccess == true && resultBool.Data)
                                    authorized = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("API Auth: " + ex.Message);
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Could not reach server. Check connection.";
                        return;
                    }

                    if (authorized && string.IsNullOrWhiteSpace(role))
                        role = await GetRoleFromApiAsync(username).ConfigureAwait(true);

                    if (!authorized)
                    {
                        lblAuthStatus.ForeColor = AccRed;
                        lblAuthStatus.Text = "⛔  Invalid username or password.";
                        return;
                    }

                    bool isSupervisor = role.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);
                    bool isStoreManager = role.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                                       || role.Equals("Store Manager", StringComparison.OrdinalIgnoreCase);

                    if (isCashier)
                    {
                        hasPermission = isSupervisor || isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = $"⛔  Role '{role}' cannot authorise quantity reduction.";
                            return;
                        }
                    }
                    else
                    {
                        hasPermission = isStoreManager;
                        if (!hasPermission)
                        {
                            lblAuthStatus.ForeColor = AccRed;
                            lblAuthStatus.Text = isSupervisor
                                ? "⛔  Supervisors need Store Manager approval to reduce quantity."
                                : $"⛔  Role '{role}' cannot authorise this reduction.";
                            return;
                        }
                    }

                    lblAuthStatus.ForeColor = TextGreen;
                    lblAuthStatus.Text = $"✓  Authorised as {role}";
                    await Task.Delay(400);
                    dlg.Close();

                    item.Qty--;
                    RefreshAfterCartChange();
                    ShowStatus($"✓ Quantity reduced — authorised by {username} ({role}).", true);
                }
                catch (Exception ex)
                {
                    lblAuthStatus.ForeColor = AccRed;
                    lblAuthStatus.Text = "Error: " + ex.Message;
                }
                finally { btnAuth.Enabled = true; }
            }

            btnAuth.Click += (s, e) => DoAuth();
            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; DoAuth(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };
            dlg.Controls.AddRange(new Control[]
            {
        pnlHead, lblItem, lblRoleBadge,
        lblUser, txtUser, lblPass, txtPass,
        lblAuthStatus, btnAuth, btnCancel
            });
            dlg.Shown += (s, e) => txtUser.Focus();
            dlg.ShowDialog(this);
        }
        // ══════════════════════════════════════════════════════════════════════
        //  Shared helper: resolve role by username via API
        // ══════════════════════════════════════════════════════════════════════
        private async Task<string> GetRoleFromApiAsync(string username)
        {
            try
            {
                var api = new ApiService();
                string json = await api.GetAsync($"api/POSPermission/role-by-username?username={username}")
                    .ConfigureAwait(true);

                if (!string.IsNullOrEmpty(json))
                {
                    var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var result = JsonSerializer.Deserialize<ApiResponse<string>>(json, opts);
                    if (result?.IsSuccess == true && !string.IsNullOrWhiteSpace(result.Data))
                        return result.Data.Trim();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetRoleFromApiAsync: " + ex.Message);
            }
            return "";
        }
        private async Task<(bool authorized, string role)> VerifyRoleFromSQLite(string userId, string password)
        {
            if (!System.IO.File.Exists(_dbPath)) return (false, "");
            try
            {
                return await Task.Run(() =>
                {
                    using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                    conn.Open();
                    const string sql = @"
                SELECT p.RoleName FROM Users u
                INNER JOIN POSPermission p ON u.RoleID = p.RoleID
                WHERE u.Email = @UserID AND u.Password = @Password LIMIT 1;";
                    using var cmd = new SQLiteCommand(sql, conn);
                    if (int.TryParse(userId, out int idInt))
                        cmd.Parameters.Add("@UserID", System.Data.DbType.Int32).Value = idInt;
                    else
                        cmd.Parameters.AddWithValue("@UserID", userId);
                    cmd.Parameters.AddWithValue("@Password", password.Trim());
                    var result = cmd.ExecuteScalar();
                    if (result != null)
                    {
                        string roleName = result.ToString().Trim();
                        // Any role that exists in POSPermission and has VoidLine=1 is authorized
                        bool isAuthorized =
                            roleName.Equals("Cashier", StringComparison.OrdinalIgnoreCase)
                         || roleName.Equals("Supervisor", StringComparison.OrdinalIgnoreCase)
                         || roleName.Equals("StoreManager", StringComparison.OrdinalIgnoreCase)
                         || roleName.Equals("Store Manager", StringComparison.OrdinalIgnoreCase);
                        return (isAuthorized, roleName);
                    }
                    return (false, "");
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { Debug.WriteLine("VerifyRole: " + ex.ToString()); return (false, ""); }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  CART ITEM POPUP
        // ══════════════════════════════════════════════════════════════════════
        private void ShowCartItemDialog(CartItem item)
        {
            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(28, 32, 42),
                ClientSize = new Size(420, 420),
                KeyPreview = true,
                ShowInTaskbar = false
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 12);
            dlg.Paint += (sp, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(60, 65, 90), 1.5f))
                using (var path = RoundedPath(new Rectangle(1, 1, dlg.Width - 2, dlg.Height - 2), 12))
                    pe.Graphics.DrawPath(pen, path);
            };

            // ── Header ────────────────────────────────────────────────────────────────
            var pnlHead = new Panel { BackColor = Color.FromArgb(42, 46, 58), Size = new Size(420, 50), Location = Point.Empty };
            var lblTitle = new Label
            {
                Text = item.Name,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(350, 50),
                Location = new Point(16, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var btnClose = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI", 11F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(42, 50),
                Location = new Point(378, 0),
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) => dlg.Close();
            pnlHead.Controls.AddRange(new Control[] { lblTitle, btnClose });

            // ── Helper: underlined field ──────────────────────────────────────────────
            int fieldY = 66;
            TextBox AddField(string label, string value, Color accent)
            {
                dlg.Controls.Add(new Label
                {
                    Text = label,
                    Font = new Font("Segoe UI", 8.5F),
                    ForeColor = TextMuted,
                    BackColor = Color.Transparent,
                    Size = new Size(120, 32),
                    Location = new Point(20, fieldY),
                    TextAlign = ContentAlignment.MiddleLeft
                });
                var tb = new TextBox
                {
                    Text = value,
                    Font = new Font("Segoe UI", 11F),
                    ForeColor = TextWhite,
                    BackColor = Color.FromArgb(38, 42, 54),
                    BorderStyle = BorderStyle.FixedSingle,
                    Size = new Size(260, 30),
                    Location = new Point(140, fieldY + 1),
                    TextAlign = System.Windows.Forms.HorizontalAlignment.Right
                };
                var bar = new Panel
                {
                    BackColor = Color.FromArgb(55, 60, 78),
                    Size = new Size(260, 2),
                    Location = new Point(140, fieldY + 31)
                };
                tb.Enter += (s, e) => { bar.BackColor = accent; tb.SelectAll(); };
                tb.Leave += (s, e) => bar.BackColor = Color.FromArgb(55, 60, 78);
                dlg.Controls.AddRange(new Control[] { tb, bar });
                fieldY += 42;
                return tb;
            }

            var tbPrice = AddField($"Price ({_currencySymbol})", item.Price.ToString("F2"), AccOrange);
            tbPrice.ReadOnly = true;
            tbPrice.TabStop = false;
            tbPrice.Cursor = Cursors.Default;
            tbPrice.BackColor = Color.FromArgb(30, 33, 42);
            tbPrice.ForeColor = TextMuted;

            var tbDisc = AddField("Discount %", item.DiscountPct.ToString("F1"), AccCyan); 

            var tbQty = AddField("Quantity", item.Qty.ToString(), AccBlue);

            dlg.Controls.Add(new Label
            {
                Text = "Tax",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Size = new Size(120, 32),
                Location = new Point(20, fieldY),
                TextAlign = ContentAlignment.MiddleLeft
            });

            var cmbLineTax = new ComboBox
            {
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(260, 30),
                Location = new Point(140, fieldY + 1)
            };
            cmbLineTax.Items.Add("No Tax");
            foreach (var t in _taxMaster) cmbLineTax.Items.Add($"{t.TaxCode} ({t.TaxPercentage:F1}%)");

            int curTaxIdx = item.TaxId > 0 ? _taxMaster.FindIndex(t => t.TaxId == item.TaxId) + 1 : 0;
            cmbLineTax.SelectedIndex = curTaxIdx >= 0 ? curTaxIdx : 0;
            dlg.Controls.Add(cmbLineTax);
            fieldY += 42;


            cmbLineTax.Items.Add("No Tax");
            foreach (var t in _taxMaster)
                cmbLineTax.Items.Add($"{t.TaxCode} ({t.TaxPercentage:F1}%)");

        
            cmbLineTax.SelectedIndex = curTaxIdx >= 0 ? curTaxIdx : 0;

            dlg.Controls.Add(cmbLineTax);
            fieldY += 42;   // keep layout consistent with AddField's spacing

            // ── Price Group section (D365 mode only) ─────────────────────────────────
            bool hasGroups = _isD365Mode
                             && !string.IsNullOrWhiteSpace(item.Barcode)
                             && _d365Details.ContainsKey(item.Barcode)
                             && _d365Details[item.Barcode].Count > 0;

            ComboBox cmbPriceGroup = null;
            Label lblAuthBadge = null;

            if (hasGroups)
            {
                var details = _d365Details[item.Barcode];

                dlg.Controls.Add(new Panel
                {
                    BackColor = Color.FromArgb(50, 54, 66),
                    Size = new Size(380, 1),
                    Location = new Point(20, fieldY + 4)
                });
                fieldY += 14;

                dlg.Controls.Add(new Label
                {
                    Text = "PRICE GROUP  (AccountRelation)",
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(80, 90, 110),
                    BackColor = Color.Transparent,
                    AutoSize = true,
                    Location = new Point(20, fieldY)
                });
                fieldY += 20;

                cmbPriceGroup = new ComboBox
                {
                    Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                    ForeColor = TextWhite,
                    BackColor = Color.FromArgb(38, 42, 54),
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    FlatStyle = FlatStyle.Flat,
                    Size = new Size(380, 30),
                    Location = new Point(20, fieldY)
                };
                fieldY += 38;

                var groups = details
                    .Select(d => string.IsNullOrWhiteSpace(d.AccountRelation) ? "(default)" : d.AccountRelation)
                    .Distinct()
                    .OrderBy(g => g)
                    .ToList();
                foreach (var g in groups) cmbPriceGroup.Items.Add(g);

                int matchIdx = 0;
                for (int i = 0; i < details.Count; i++)
                {
                    if (details[i].Amount == item.Price)
                    {
                        string grp = string.IsNullOrWhiteSpace(details[i].AccountRelation)
                                     ? "(default)" : details[i].AccountRelation;
                        matchIdx = groups.IndexOf(grp);
                        break;
                    }
                }
                cmbPriceGroup.SelectedIndex = Math.Max(0, matchIdx);
                dlg.Controls.Add(cmbPriceGroup);

                lblAuthBadge = new Label
                {
                    Text = "",
                    Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                    ForeColor = AccRed,
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(380, 20),
                    Location = new Point(20, fieldY),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Visible = false
                };
                dlg.Controls.Add(lblAuthBadge);
                fieldY += 24;

                bool _authInProgress = false;
                int _lastGoodIndex = cmbPriceGroup.SelectedIndex;

                cmbPriceGroup.SelectedIndexChanged += async (s, ev) =>
                {
                    if (_authInProgress) return;
                    int newIndex = cmbPriceGroup.SelectedIndex;
                    if (newIndex == _lastGoodIndex) return;

                    string newGroup = cmbPriceGroup.SelectedItem?.ToString() ?? "";
                    var targetDetail = details.FirstOrDefault(d =>
                        (string.IsNullOrWhiteSpace(d.AccountRelation) ? "(default)" : d.AccountRelation)
                        .Equals(newGroup, StringComparison.OrdinalIgnoreCase));
                    if (targetDetail == null) return;

                   
                    _lastGoodIndex = newIndex;
                    tbPrice.Text = targetDetail.Amount.ToString("F2");

                    lblAuthBadge.Text = $"✓  Authorised — Price Group '{newGroup}'  ({Fmt(targetDetail.Amount)})";
                    lblAuthBadge.ForeColor = TextGreen;
                    lblAuthBadge.Visible = true;
                };
            }


            // ── Divider + hint ────────────────────────────────────────────────────────
            dlg.Controls.Add(new Panel
            {
                BackColor = Color.FromArgb(50, 55, 70),
                Size = new Size(380, 1),
                Location = new Point(20, fieldY + 2)
            });
            fieldY += 12;
            dlg.Controls.Add(new Label
            {
                Text = "Enter = Save    Esc = Cancel",
                Font = new Font("Segoe UI", 7.5F),
                ForeColor = Color.FromArgb(80, 90, 110),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, fieldY)
            });
            fieldY += 22;

            // ── Action buttons ────────────────────────────────────────────────────────
            Button MakeBtn(string text, Color bg, int x, int width)
            {
                var b = new Button
                {
                    Text = text,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                    ForeColor = TextWhite,
                    BackColor = bg,
                    FlatStyle = FlatStyle.Flat,
                    Size = new Size(width, 38),
                    Location = new Point(x, fieldY),
                    Cursor = Cursors.Hand
                };
                b.FlatAppearance.BorderSize = 0;
                b.Region = MakeRoundedRegion(b.Size, 7);
                return b;
            }

            var btnSave = MakeBtn("Save  ✓", AccGreen, 20, 185);
            var btnDelete = MakeBtn("Delete  🗑", AccRed, 215, 185);

            // ── Save logic ────────────────────────────────────────────────────────────
            async void DoSave()
            {
                bool ok = true;

                if (decimal.TryParse(tbDisc.Text.Trim(), out decimal nd) && nd >= 0 && nd <= 100)
                    item.DiscountPct = nd;
                else { ok = false; tbDisc.BackColor = Color.FromArgb(80, 30, 30); tbDisc.Focus(); }

                if (ok && int.TryParse(tbQty.Text.Trim(), out int nq) && nq > 0)
                {
                    decimal unitsPerPack = GetUnitsPerPackForCartItem(item);
                    decimal available = await GetLiveAvailableStockAsync(
                        item.ItemId, excludeCartItemName: item.Name, excludeUom: item.UOM).ConfigureAwait(true);
                    if (!POSAPP.Printer.StockSettings.AllowOutOfStockSale && nq * unitsPerPack > available)
                    {
                        ok = false;
                        tbQty.BackColor = Color.FromArgb(80, 30, 30);
                        tbQty.Focus();
                        decimal maxPackQty = Math.Floor(available / unitsPerPack);
                        ShowOutOfStock(maxPackQty <= 0
                            ? $"{item.Name} is out of stock."
                            : $"Only {maxPackQty:F0} × {item.UOMName} of {item.Name} available.");
                    }
                    else
                    {
                        item.Qty = nq;
                    }
                }
                else if (ok) { ok = false; tbQty.BackColor = Color.FromArgb(80, 30, 30); tbQty.Focus(); }

                if (ok && hasGroups && cmbPriceGroup != null)
                {
                    string selectedGroup = cmbPriceGroup.SelectedItem?.ToString() ?? "";
                    var matchedDetail = _d365Details[item.Barcode].FirstOrDefault(d =>
                        (string.IsNullOrWhiteSpace(d.AccountRelation) ? "(default)" : d.AccountRelation)
                        .Equals(selectedGroup, StringComparison.OrdinalIgnoreCase));

                    if (matchedDetail != null)
                        item.Price = matchedDetail.Amount;
                }


                if (ok)
                {
                    if (cmbLineTax.SelectedIndex <= 0)
                    {
                        item.TaxId = 0; item.TaxCode = ""; item.TaxPercentage = 0m;
                    }
                    else
                    {
                        var t = _taxMaster[cmbLineTax.SelectedIndex - 1];
                        item.TaxId = t.TaxId; item.TaxCode = t.TaxCode; item.TaxPercentage = t.TaxPercentage;
                    }

                    RefreshAfterCartChange();   
                    dlg.Close();
                }
            }

            btnSave.Click += (s, e) => DoSave();
            btnDelete.Click += (s, e) => { dlg.Close(); ShowDeleteAuthDialog(item); };
            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; DoSave(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; dlg.Close(); }
            };

            dlg.ClientSize = new Size(420, fieldY + 52);
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, 12);

            tbPrice.TabIndex = 0;
            tbDisc.TabIndex = 1;
            tbQty.TabIndex = 2;
            btnSave.TabIndex = 3;
            btnDelete.TabIndex = 4;

            dlg.Controls.Add(pnlHead);
            dlg.Controls.Add(btnSave);
            dlg.Controls.Add(btnDelete);
            dlg.Shown += (s, e) => { tbDisc.Focus(); tbDisc.SelectAll(); };

            dlg.ShowDialog(this);
            dlg.Dispose();
        }

        // ══════════════════════════════════════════════════════════════════════
        //  SMALL BUTTON
        // ══════════════════════════════════════════════════════════════════════
        private Button MakeSmallBtn(string text, Point loc, Color bg)
        {
            var b = new Button
            {
                Text = text,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Size = new Size(24, 24),
                Location = loc,
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter,
                UseCompatibleTextRendering = true
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg);
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(bg);
            b.Region = MakeRoundedRegion(b.Size, 5);
            return b;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  NUMPAD DISPLAY
        // ══════════════════════════════════════════════════════════════════════
        private void BuildNumpadDisplay()
        {
            txtSplitCash.BackColor = Color.FromArgb(42, 46, 56);
            txtSplitUpi.BackColor = Color.FromArgb(42, 46, 56);
            txtSplitCard.BackColor = Color.FromArgb(42, 46, 56);
            txtSplitCash.Font = new Font("Consolas", 13F, FontStyle.Bold);
            txtSplitUpi.Font = new Font("Consolas", 13F, FontStyle.Bold);
            txtSplitCard.Font = new Font("Consolas", 13F, FontStyle.Bold);
        }

   
        // ── Shows remaining amount due (or change/paid state) in the big centre banner ──
        private void UpdateGrandTotalBigDisplay()
        {
            if (lblGrandTotalBig == null) return;

            decimal grand = GrandTotal();
            decimal paid = _splitCash + _splitUpi + _splitCard;
            decimal remaining = grand - paid;

            if (_cart.Count == 0)
            {
                lblGrandTotalBig.Text = Fmt(0m);   // was "P 0.00"
                lblGrandTotalBig.ForeColor = Color.FromArgb(130, 140, 158); // muted grey
            }
            else if (_isCreditSale)                                   // ← ADD HERE
            {
                lblGrandTotalBig.Text = "CREDIT: " + Fmt(grand);
                lblGrandTotalBig.ForeColor = AccPurple;
            }
            else if (remaining > 0.001m)
            {
                lblGrandTotalBig.Text = "DUE: " + Fmt(remaining);
                lblGrandTotalBig.ForeColor = Color.FromArgb(251, 146, 60); // orange — still owing
            }
            else if (remaining < -0.001m)
            {
                decimal change = -remaining;
                lblGrandTotalBig.Text = "CHANGE: " + Fmt(change);
                lblGrandTotalBig.ForeColor = Color.FromArgb(52, 211, 153); // green — change due back
            }
            else
            {
                lblGrandTotalBig.Text = "PAID: " + Fmt(grand);
                lblGrandTotalBig.ForeColor = Color.FromArgb(52, 211, 153); // green — exact
            }
        }

        //private decimal GrandTotal()
        //{
        //    decimal gross = _cart.Sum(i => i.Price * i.Qty);
        //    decimal discAmt = _cart.Sum(i => i.DiscountAmt);
        //    decimal after = gross - discAmt;
        //    return after + Math.Round(after * _taxRate, 2);
        //}

        private void nudDiscount_ValueChanged(object sender, EventArgs e)
        {
            decimal pct = nudDiscount.Value;
            foreach (var i in _cart) i.DiscountPct = pct;
            RefreshAfterCartChange();
            ShowStatus($"Applied {pct:F1}% discount to all items.", true);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  SPLIT PAYMENT
        // ══════════════════════════════════════════════════════════════════════
        private void SetActiveSplit(string field)
        {
            _activeSplit = field;
            _numpadBuffer = "";

            Color normal = PanelDark2, active = Color.FromArgb(30, 60, 45);
            panelSplitCash.BackColor = field == "cash" ? active : normal;
            panelSplitUpi.BackColor = field == "upi" ? active : normal;
            panelSplitCard.BackColor = field == "card" ? active : normal;
            lblCashTitle.ForeColor = field == "cash" ? AccGreen : TextMuted;
            lblUpiTitle.ForeColor = field == "upi" ? AccGreen : TextMuted;
            lblCardTitle.ForeColor = field == "card" ? AccGreen : TextMuted;

            if (field == "cash") { _splitCash = 0m; txtSplitCash.Text = ""; }
            else if (field == "upi") { _splitUpi = 0m; txtSplitUpi.Text = ""; }
            else if (field == "card") { _splitCard = 0m; txtSplitCard.Text = ""; }

            this.ActiveControl = null;

            UpdateSplitDisplay();
            UpdateGrandTotalBigDisplay();
        }

        private void panelSplitCash_Click(object sender, EventArgs e) => SetActiveSplit("cash");
        private void panelSplitCard_Click(object sender, EventArgs e)
        {
            SetActiveSplit("card");
        }



        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool inTextBox = txtSearch.Focused || txtCustomer.Focused;
            if (!inTextBox)
            {
                if (keyData == Keys.F8) { OpenFloatManager(); return true; }
            }
            if (keyData == Keys.Escape) { ExitToDashboard(); return true; }
            if (keyData == Keys.F1)
            {
                btnTenderSale_Click(null, null);
                return true;
            }
            if (keyData == Keys.F5) { txtSearch.Focus(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }


        private void NumpadPress(string key)
        {
            // ── Back / clear always allowed ────────────────────────────────────
            if (key == "back")
            {
                if (_numpadBuffer.Length > 0)
                    _numpadBuffer = _numpadBuffer[..^1];

                decimal.TryParse(_numpadBuffer, out decimal clearedVal);
                if (_activeSplit == "cash") _splitCash = clearedVal;
                else if (_activeSplit == "upi") _splitUpi = clearedVal;
                else if (_activeSplit == "card") _splitCard = clearedVal;

                UpdateSplitDisplay();
                UpdateGrandTotalBigDisplay();   // ← ADD
                return;
            }

            if (key == "clear")
            {
                _numpadBuffer = "";
                if (_activeSplit == "cash") _splitCash = 0m;
                else if (_activeSplit == "upi") _splitUpi = 0m;
                else if (_activeSplit == "card") _splitCard = 0m;

                UpdateSplitDisplay();
                UpdateGrandTotalBigDisplay();   // ← ADD
                return;
            }

            // ── Calculate what others have already committed ───────────────────
            decimal otherTotal = _activeSplit == "cash" ? _splitUpi + _splitCard
                               : _activeSplit == "upi" ? _splitCash + _splitCard
                               : _splitCash + _splitUpi;

            decimal grand = GrandTotal();
            decimal maxAllow = Math.Max(0m, grand - otherTotal);

            // ── Block new digit if this split already covers the remaining ─────
            if (_activeSplit != "cash" && otherTotal >= grand - 0.001m)
            {
                ShowStatus("✓ Payment already covered — press Tender.", true);
                return;
            }

            // ── Build the new buffer ───────────────────────────────────────────
            if (key == ".")
            {
                if (!_numpadBuffer.Contains(".") && _numpadBuffer.Length < 10)
                    _numpadBuffer += ".";
            }
            else
            {
                if (_numpadBuffer.Length < 10)
                    _numpadBuffer += key;
            }

            // ── Parse typed value ──────────────────────────────────────────────
            decimal.TryParse(_numpadBuffer, out decimal typed);

            // ── Clamp: Bank/Card cannot exceed remaining (Cash can overpay) ────
            if (_activeSplit != "cash" && typed > maxAllow + 0.001m)
            {
                _numpadBuffer = maxAllow.ToString("F2");
                typed = maxAllow;
                ShowStatus($"⚠ Max for this method: {Fmt(maxAllow)}", false);
            }

            // ── Commit to the correct split field ─────────────────────────────
            if (_activeSplit == "cash") _splitCash = typed;
            else if (_activeSplit == "upi") _splitUpi = typed;
            else if (_activeSplit == "card") _splitCard = typed;

            // ── Block if total is now complete ────────────────────────────────
            // ── Block if total is now complete ────────────────────────────────
            decimal newTotal = _splitCash + _splitUpi + _splitCard;
            if (newTotal >= grand - 0.001m && _activeSplit != "cash")
                ShowStatus("✓ Payment complete — press Tender to finalise.", true);

            UpdateSplitDisplay();
            UpdateGrandTotalBigDisplay();
        }
        // AFTER
        private void NumpadBtn_Click(object sender, EventArgs e)
        {
            if (_cart.Count == 0) { ShowStatus("Cart is empty.", false); return; }

            var b = (Button)sender; NumpadPress(b.Tag?.ToString() ?? b.Text);
        }

        private void UpdateSplitDisplay()
        {
            // ── Balance display is always shown now — payment happens on this screen ──
            if (lblSplitBalance != null)
                lblSplitBalance.Visible = true;

            decimal grand = GrandTotal();
            decimal cash = _splitCash;
            decimal upi = _splitUpi;
            decimal card = _splitCard;
            decimal totalEntered = cash + upi + card;
            decimal remaining = grand - totalEntered;
            decimal change = totalEntered - grand;
            decimal floatBal = ShiftState.IsOpen ? ShiftState.CurrentFloat : 0m;

            // ── Update textboxes ─────────────────────────────────────────────
            txtSplitCash.Text = (_activeSplit == "cash" && _numpadBuffer.Length > 0)
                ? _numpadBuffer : (cash > 0 ? cash.ToString("F2") : "");
            txtSplitUpi.Text = (_activeSplit == "upi" && _numpadBuffer.Length > 0)
                ? _numpadBuffer : (upi > 0 ? upi.ToString("F2") : "");
            txtSplitCard.Text = (_activeSplit == "card" && _numpadBuffer.Length > 0)
                ? _numpadBuffer : (card > 0 ? card.ToString("F2") : "");

            // ... rest of the method stays exactly as it was ...

            // ── Textbox colors ─────────────────────────────────────────────────
            txtSplitCash.ForeColor = cash > 0 ? AccGreen : Color.FromArgb(70, 80, 90);
            txtSplitUpi.ForeColor = upi > 0 ? AccBlue : Color.FromArgb(70, 80, 90);
            txtSplitCard.ForeColor = card > 0 ? AccPurple : Color.FromArgb(70, 80, 90);

            // ── Panel highlight colors ─────────────────────────────────────────
            panelSplitCash.BackColor = _activeSplit == "cash"
                ? (_numpadBuffer.Length > 0 ? Color.FromArgb(20, 80, 40) : Color.FromArgb(30, 60, 45))
                : PanelDark2;
            panelSplitUpi.BackColor = _activeSplit == "upi"
                ? (_numpadBuffer.Length > 0 ? Color.FromArgb(20, 50, 100) : Color.FromArgb(25, 45, 80))
                : PanelDark2;
            panelSplitCard.BackColor = _activeSplit == "card"
                ? (_numpadBuffer.Length > 0 ? Color.FromArgb(70, 30, 110) : Color.FromArgb(55, 25, 90))
                : PanelDark2;

            // ── Title colors ───────────────────────────────────────────────────
            lblCashTitle.ForeColor = _activeSplit == "cash" ? AccGreen : TextMuted;
            lblUpiTitle.ForeColor = _activeSplit == "upi" ? AccBlue : TextMuted;
            lblCardTitle.ForeColor = _activeSplit == "card" ? AccPurple : TextMuted;

            // ── Lock panels that are already filled and total is met ───────────
            bool isPaid = totalEntered >= grand - 0.001m;

            panelSplitCash.Enabled = !isPaid || _activeSplit == "cash" || cash > 0;
            panelSplitUpi.Enabled = !isPaid || _activeSplit == "upi" || upi > 0;
            panelSplitCard.Enabled = !isPaid || _activeSplit == "card" || card > 0;

            if (isPaid)
            {
                if (cash == 0) panelSplitCash.BackColor = Color.FromArgb(28, 30, 38);
                if (upi == 0) panelSplitUpi.BackColor = Color.FromArgb(28, 30, 38);
                if (card == 0) panelSplitCard.BackColor = Color.FromArgb(28, 30, 38);
            }

            // ── Build balance display ──────────────────────────────────────────
            // ── Only show what's been entered per method — no remaining/change text here ──
            var parts = new List<string>();
            if (cash > 0) parts.Add($"💵 Cash {Fmt(cash)}");
            if (upi > 0) parts.Add($"🏦 Bank {Fmt(upi)}");
            if (card > 0) parts.Add($"💳 Card {Fmt(card)}");

            lblSplitBalance.Text = parts.Count == 0 ? "" : string.Join("  +  ", parts) + $"  =  {Fmt(totalEntered)}";
            lblSplitBalance.ForeColor = TextMuted;
            lblSplitBalance.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            lblSplitBalance.Height = 44;

            if (lblSplitBalance.Parent != null)
            {
                int availW = lblSplitBalance.Parent.ClientSize.Width
                             - lblSplitBalance.Parent.Padding.Left
                             - lblSplitBalance.Parent.Padding.Right
                             - 20;
                lblSplitBalance.Width = Math.Max(300, availW);
            }
        }


        private void btnSplitExact_Click(object sender, EventArgs e)
        {
            decimal grand = GrandTotal();
            decimal others = _activeSplit == "cash" ? _splitUpi + _splitCard
                           : _activeSplit == "upi" ? _splitCash + _splitCard
                           : _splitCash + _splitUpi;
            decimal fill = Math.Max(0, grand - others);
            _numpadBuffer = fill.ToString("F0");
            if (_activeSplit == "cash") _splitCash = fill;
            else if (_activeSplit == "upi") _splitUpi = fill;
            else if (_activeSplit == "card") _splitCard = fill;
            UpdateSplitDisplay();
            UpdateGrandTotalBigDisplay();
        }


        private void ApplyNumpad()
        {
            decimal.TryParse(_numpadBuffer, out decimal val);
            if (_activeSplit == "cash") _splitCash = val;
            else if (_activeSplit == "upi") _splitUpi = val;
            else if (_activeSplit == "card") _splitCard = val;
            UpdateSplitDisplay();
            UpdateGrandTotalBigDisplay();
        }
        // Fire-and-forget wrapper so existing callers that expect a void method still compile
        // Fire-and-forget wrapper so existing callers that expect a void method still compile
        public void SaveAsPendingInvoice() => _ = SaveAsPendingInvoiceAsync();

        public async Task<(bool Success, string InvoiceNo, decimal Grand)> SaveAsPendingInvoiceAsync()
        {
            if (_cart.Count == 0) { ShowStatus("Cart is empty.", false); return (false, null, 0m); }

            decimal grand = GrandTotal();

            // Create the Sales Order on the server — this IS the pending record now.
            // No local copy is saved; PendingInvoicesForm reads SO rows live from the API.
            string customer = string.IsNullOrWhiteSpace(_customerNameValue) ? DEFAULT_CUSTOMER_NAME : _customerNameValue;
            int customerId = _selectedCustomer?.CustomerID ?? 0;

            var soResult = await CreateSalesOrderFromCartAsync(
                SalesRepository.NextInvoiceNo(), customer, customerId, grand).ConfigureAwait(true);
            if (!soResult.Success)
            {
                ShowStatus("⚠ Failed to save Sales Order. Please check connection and try again.", false);
                return (false, null, 0m);   // cart stays intact — nothing was persisted anywhere
            }

            string invoiceNo = !string.IsNullOrWhiteSpace(soResult.SoNumber)
                ? soResult.SoNumber
                : SalesRepository.NextInvoiceNo();

            AddToRecentSales(invoiceNo, grand);
            ShowStatus($"✓ Sales Order saved: {invoiceNo}", true);

            ResetSale();

            return (true, invoiceNo, grand);
        }

        // ── Builds the payload and posts to /api/SalesOrder ─────────────────────────
        private async Task<(bool Success, int? SoId, string? SoNumber)> CreateSalesOrderFromCartAsync(
           string invoiceNo, string customerName, int customerId, decimal grandTotal)
        {
            try
            {
                bool online = await Task.Run(() => GetOnline()).ConfigureAwait(true);

                if (online && customerId <= 0)
                    customerId = await SalesOrderApi.GetCustomerIdByNameAsync(customerName).ConfigureAwait(true);

                var nameToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (online)
                {
                    try
                    {
                        var idByName = await SalesOrderApi.GetItemNameMapAsync().ConfigureAwait(true);
                        nameToId = idByName.GroupBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                                           .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);
                    }
                    catch { /* fall back to cached ItemId on the cart line */ }
                }

                var lines = new List<CreateSOLinePayload>();
                decimal totalLineTax = 0m;
                var invalidItems = new List<string>();

                foreach (var item in _cart)
                {
                    if (string.IsNullOrWhiteSpace(item.Name)) { invalidItems.Add("(blank item name)"); continue; }

                    // Prefer the ID already resolved from the (local-cached) item map; barcode is NOT an item id.
                    int itemId = item.ItemId;
                    if (itemId <= 0) nameToId.TryGetValue(item.Name, out itemId);
                    if (itemId <= 0) { invalidItems.Add(item.Name); continue; }

                    // ── NEW: neither the name map nor the barcode fallback resolved an ID ──
                    if (itemId <= 0)
                    {
                        invalidItems.Add(item.Name);
                        continue;
                    }

                    decimal lineTax = _taxAlreadyIncluded ? 0m : item.TaxAmt;
                    totalLineTax += lineTax;

                    int resolvedUom = item.UOM > 0 ? item.UOM : 1;
                    decimal unitsPerPack = GetUnitsPerPackForCartItem(item);
                    decimal qtyInBaseUnits = item.Qty * unitsPerPack;

                    lines.Add(new CreateSOLinePayload
                    {
                        ItemId = itemId,
                        Qty = qtyInBaseUnits,
                        UOM = resolvedUom,
                        UnitPrice = item.Price,
                        DiscountPercent = item.DiscountPct,
                        DiscountAmount = item.DiscountAmt,
                        TaxID = item.TaxId,                 // ← FIXED
                        TaxPercentage = item.TaxPercentage, // ← FIXED
                        Charges = item.Charges,             // ← wired
                        Tax = lineTax,
                        Total = item.Total
                    });
                }

                // ── NEW: abort before hitting the API if any line couldn't be resolved ──
                if (invalidItems.Count > 0)
                {
                    string msg = "⛔ Cannot create Sales Order — Item ID/Name missing for: "
                               + string.Join(", ", invalidItems);
                    Debug.WriteLine("CreateSalesOrderFromCartAsync: " + msg);
                    ShowStatus(msg, false);
                    return (false, null, null);
                }

                // ── NEW: guard against an empty cart producing a line-less SO ──
                if (lines.Count == 0)
                {
                    ShowStatus("⛔ Cannot create Sales Order — no valid items to save.", false);
                    return (false, null, null);
                }

                var payload = new CreateSalesOrderPayload
                {
                    CompanyID = _companyId,
                    StoreID = _storeId,
                    CustomerId = customerId,
                    PaymentTermID = _selectedPaymentTerm?.PaymentTermID ?? 0,

                    DeliveryDate = DateTime.SpecifyKind(_deliveryDate.Date, DateTimeKind.Utc),
                    SOAmount = (int)Math.Round(grandTotal, MidpointRounding.AwayFromZero),
                    Currency = string.IsNullOrWhiteSpace(_currencySymbol) ? "P" : _currencySymbol,
                    SOType = "Sales Order",
                    SODiscountAmt = _cart.Sum(i => i.DiscountAmt),
                    SOTax = totalLineTax,
                    SOCharges = CompanyChargesTotal(),
                    CurrencyID = _currencyId,
                    SODiscountID = 0,
                    SOTaxID = _selectedTax?.TaxId ?? 0,
                    DeliveryAddress = string.IsNullOrWhiteSpace(_customerAddressValue) ? "N/A" : _customerAddressValue,
                  
                    Status = "Confirm",
                    WinPos="Y",
                    Lines = lines,
                    Charges = _charges.Select(c => new CreateSOChargePayload
                    {
                        ChargesID = c.ChargesID,
                        Amount = c.Amount,
                        CurrencyID = c.CurrencyID > 0 ? c.CurrencyID : _currencyId,
                        Type = c.Type,
                        ApplyTo = c.ApplyTo
                    }).ToList()
                };
                _lastOrderQueuedOffline = false;

                if (!online)
                {
                    if (await QueueOfflineSalesOrderAsync(invoiceNo, payload).ConfigureAwait(true))
                    {
                        _lastOrderQueuedOffline = true;
                        ShowStatus($"📴 Offline — sale {invoiceNo} saved locally, will sync automatically.", true);
                        return (true, null, invoiceNo);
                    }
                    return (false, null, null);
                }

                var result = await SalesOrderApi.CreateSalesOrderAsync(payload).ConfigureAwait(true);
                // ════════ NEW BLOCK ENDS HERE ════════

                // ── this existing block stays as-is, directly below ──
                if (!result.Success)
                {
                    Debug.WriteLine($"CreateSalesOrderFromCartAsync: API call failed for {invoiceNo} — queuing offline.");
                    bool queued = await QueueOfflineSalesOrderAsync(invoiceNo, payload).ConfigureAwait(true);
                    if (queued)
                    {
                        _lastOrderQueuedOffline = true;
                        ShowStatus($"📴 Offline — Sales Order {invoiceNo} queued, will sync automatically.", true);
                        return (true, null, invoiceNo);
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("CreateSalesOrderFromCartAsync: " + ex.Message);
                return (false, null, null);
            }
        }

        // ── Mirrors processSaleStock() in SalesOrderEntry.jsx — reduces server-side stock ──
        
        // ── Mirrors processSaleStock() in SalesOrderEntry.jsx — reduces server-side stock ──
        private static readonly HttpClient SharedHttp = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        private static void ApplyAuthHeader()
        {
            if (!string.IsNullOrWhiteSpace(CurrentUser.Token))
            {
                SharedHttp.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue(
                        "Bearer",
                        CurrentUser.Token);
            }
            else
            {
                SharedHttp.DefaultRequestHeaders.Authorization = null;
            }
        }

        private static HttpClient CreateAuthedClient(TimeSpan? timeout = null)
        {
            var client = new HttpClient();

            if (timeout.HasValue)
                client.Timeout = timeout.Value;

            if (!string.IsNullOrWhiteSpace(CurrentUser.Token))
            {
                client.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue(
                        "Bearer",
                        CurrentUser.Token);
            }

            return client;
        }
        private async Task<bool> ProcessSaleStockAsync(int itemId, int companyId, decimal saleQty, string refKey)
        {
            ApplyAuthHeader();
            try
            {
                var payload = new
                {
                    ItemID = itemId,
                    CompanyID = companyId,
                    SaleQty = saleQty,
                    RequestRef = refKey   // NEW — stable per invoice+line
                };

                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");

                // Optional: pass a CancellationToken if the caller has one
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

                var resp = await SharedHttp.PostAsync(
                    $"{ApiBaseUrl}/api/stock/sale",
                    content,
                    cts.Token).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    string err = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Debug.WriteLine($"ProcessSaleStockAsync failed for item {itemId}: {(int)resp.StatusCode} {err}");
                    return false;
                }

                return true;
            }
            catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
            {
                Debug.WriteLine($"ProcessSaleStockAsync timed out for item {itemId}");
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ProcessSaleStockAsync: {ex}");
                return false;
            }
        }

        // ── Mirrors getUnitsPerPackForLine() in the React PO screen — resolves the
        //    base-unit conversion factor for a cart line's selected UOM. Base UOM = 1,
        //    any pack UOM (Case/Box/etc.) = its UnitsPerPack value. ──
        private decimal GetUnitsPerPackForCartItem(CartItem item)
        {
            if (item?.AvailableUOMs == null || item.AvailableUOMs.Count == 0) return 1m;

            var match = item.AvailableUOMs.FirstOrDefault(u => u.UomId == item.UOM);
            return (match != null && match.UnitsPerPack > 0) ? match.UnitsPerPack : 1m;
        }

        // ── Same lookup, but for offline-queued payload lines where we only have
        //    ItemId + UOM (no CartItem) — resolves via the loaded catalog instead. ──
        private decimal GetUnitsPerPackForItemUom(int itemId, int uom)
        {
            if (itemId <= 0) return 1m;

            var prod = _catalog?.FirstOrDefault(p => p.ItemId == itemId);
            if (prod?.AvailableUOMs == null || prod.AvailableUOMs.Count == 0) return 1m;

            var match = prod.AvailableUOMs.FirstOrDefault(u => u.UomId == uom);
            return (match != null && match.UnitsPerPack > 0) ? match.UnitsPerPack : 1m;
        }
        // ══════════════════════════════════════════════════════════════════════
        //  TENDER — WITH FLOAT VALIDATION + PENDING INVOICE MARK-PAID
        // ══════════════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════════════
        //  TENDER — WITH FLOAT VALIDATION + SALES ORDER CREATION
        // ══════════════════════════════════════════════════════════════════════

        // ── Shared helper — creates + confirms an SOInvoice for a given SalesOrderApiRow ──
        // ── Shared helper — creates + confirms an SOInvoice for a given SalesOrderApiRow ──
        private async Task<(bool Success, int? InvoiceId)> CreateAndConfirmSOInvoiceAsync(SalesOrderApiRow so)
        {
            if (so == null || string.IsNullOrWhiteSpace(so.SONumber)) return (false, null);

            var (newInvoiceId, soInvoiceError) = await SalesOrderApi.CreateSOInvoiceFromSalesOrderAsync(so);
            if (newInvoiceId == null)
            {
                Debug.WriteLine($"CreateAndConfirmSOInvoiceAsync: SO Invoice creation failed for {so.SONumber} — {soInvoiceError}");
                return (false, null);
            }

            SalesOrderApi.InvoicedSoNumbers.Add(so.SONumber);

            bool confirmed = await SalesOrderApi.ConfirmSOInvoiceAsync(newInvoiceId.Value).ConfigureAwait(true);
            if (!confirmed)
            {
                Debug.WriteLine($"CreateAndConfirmSOInvoiceAsync: SO Invoice #{newInvoiceId} created but confirm failed for {so.SONumber}.");
                return (false, newInvoiceId);
            }

            ShowStatus($"✓ SO Invoice #{newInvoiceId} posted.", true);
            return (true, newInvoiceId);
        }
        private async Task<bool> ShowPaymentCollectionDialogAsync(decimal grandTotal)
        {
            bool confirmed = false;
            decimal localCash = 0m, localUpi = 0m, localCard = 0m;
            string localActive = "cash";
            SalesOrderApi.BankAccountDto localBankAccount = null;
            if ((_bankAccounts == null || _bankAccounts.Count == 0) && GetOnline())
                _bankAccounts = await SalesOrderApi.GetAllBanksAsync(_companyId).ConfigureAwait(true);
            _bankAccounts ??= new();

            const int W = 420;
            const int MARGIN = 24;
            const int CONTENT_W = W - MARGIN * 2;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(22, 26, 36),
                KeyPreview = true,
                ShowInTaskbar = false
            };

            // ── Header ───────────────────────────────────────────────────────────
            var pnlHead = new Panel { BackColor = Color.FromArgb(38, 42, 54), Size = new Size(W, 56), Location = Point.Empty };
            pnlHead.Controls.Add(new Label
            {
                Text = "Collect Payment",
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(320, 56),
                Location = new Point(MARGIN, 0),
                TextAlign = ContentAlignment.MiddleLeft
            });
            var btnX = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(44, 56),
                Location = new Point(W - 44, 0),
                Cursor = Cursors.Hand
            };
            btnX.FlatAppearance.BorderSize = 0;
            btnX.FlatAppearance.MouseOverBackColor = Color.FromArgb(55, 60, 78);
            btnX.Click += (s, ev) => dlg.Close();
            pnlHead.Controls.Add(btnX);
            dlg.Controls.Add(pnlHead);

            var headerRule = new Panel { BackColor = Color.FromArgb(50, 55, 70), Size = new Size(W, 1), Location = new Point(0, 56) };
            dlg.Controls.Add(headerRule);

            // ── Sequential layout cursor ─────────────────────────────────────────
            int y = 57;

            // ── Amount due ───────────────────────────────────────────────────────
            y += 20;
            dlg.Controls.Add(new Label
            {
                Text = "AMOUNT DUE",
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false, 
                Size = new Size(W, 16), 
                Location = new Point(0, y),
                TextAlign = ContentAlignment.MiddleCenter
            });
            y += 20;

            var lblGrandDue = new Label
            {
                Text = Fmt(grandTotal),
                Font = new Font("Segoe UI", 26F, FontStyle.Bold),
                ForeColor = AccGreen,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(W, 56),          // increased from 48 → no more cropping
                Location = new Point(0, y),
                TextAlign = ContentAlignment.MiddleCenter
            };
            dlg.Controls.Add(lblGrandDue);
            y = lblGrandDue.Bottom + 20;

            // ── Method tiles ─────────────────────────────────────────────────────
            const int TILE_H = 68;
            const int TILE_GAP = 12;
            int tileW = (CONTENT_W - TILE_GAP * 2) / 3;
            int tileY = y;

            Panel MakeTile(string icon, string label, Color accent, int x)
            {
                var t = new Panel
                {
                    Size = new Size(tileW, TILE_H),
                    Location = new Point(x, tileY),
                    BackColor = Color.FromArgb(32, 36, 48),
                    Cursor = Cursors.Hand
                };
                t.Region = MakeRoundedRegion(t.Size, 10);

                var lblIcon = new Label
                {
                    Text = icon,
                    Font = new Font("Segoe UI Emoji", 15F),
                    ForeColor = accent,
                    BackColor = Color.Transparent,
                    Size = new Size(tileW, 34),
                    Location = new Point(0, 8),
                    TextAlign = ContentAlignment.MiddleCenter
                };
                var lblLbl = new Label
                {
                    Text = label,
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    ForeColor = TextMuted,
                    BackColor = Color.Transparent,
                    Size = new Size(tileW, 20),
                    Location = new Point(0, 42),
                    TextAlign = ContentAlignment.MiddleCenter
                };
                t.Controls.Add(lblIcon);
                t.Controls.Add(lblLbl);
                t.Tag = new object[] { lblIcon, lblLbl, accent };
                return t;
            }

            var tileCash = MakeTile("💵", "CASH · F2", AccGreen, MARGIN);
            var tileUpi = MakeTile("🏦", "BANK · F3", AccBlue, MARGIN + tileW + TILE_GAP);
            var tileCard = MakeTile("💳", "CARD · F4", AccPurple, MARGIN + (tileW + TILE_GAP) * 2);
            dlg.Controls.AddRange(new Control[] { tileCash, tileUpi, tileCard });
            y = tileY + TILE_H + 20;

            // ── Bank account (reserved fixed slot) ───────────────────────────────
            int bankBlockTop = y;
            var lblBankCaption = new Label
            {
                // Bank caption
                Text = "Bank Account  (F6)",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(CONTENT_W, 16),
                Location = new Point(MARGIN, bankBlockTop),
                Visible = false
            };
            var cmbBank = new ComboBox
            {
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = TextWhite,
                BackColor = Color.FromArgb(38, 42, 54),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(CONTENT_W, 32),
                Location = new Point(MARGIN, bankBlockTop + 18),
                Visible = false
            };
            foreach (var b in _bankAccounts) cmbBank.Items.Add(b.BankName);
            cmbBank.SelectedIndexChanged += (s, ev) =>
            {
                if (cmbBank.SelectedIndex >= 0 && cmbBank.SelectedIndex < _bankAccounts.Count)
                    localBankAccount = _bankAccounts[cmbBank.SelectedIndex];
            };
            dlg.Controls.Add(lblBankCaption);
            dlg.Controls.Add(cmbBank);

            const int BANK_BLOCK_H = 58;
            y = bankBlockTop + BANK_BLOCK_H;

            // ── Amount input ─────────────────────────────────────────────────────
            // ── Amount input ─────────────────────────────────────────────────────
            var lblAmountCaption = new Label
            {
                Text = "Amount",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(CONTENT_W, 16),
                Location = new Point(MARGIN, y)
            };
            dlg.Controls.Add(lblAmountCaption);
            y += 18;

            var amountWrap = new Panel
            {
                Size = new Size(CONTENT_W, 46),
                Location = new Point(MARGIN, y),
                BackColor = Color.Transparent
            };
            // NO Region – we paint everything ourselves

            var lblCurrency = new Label
            {
                Text = _currencySymbol,
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Size = new Size(36, 46),
                Location = new Point(10, 0),          // inset from left edge
                TextAlign = ContentAlignment.MiddleCenter
            };

            var txtAmount = new TextBox
            {
                Font = new Font("Consolas", 17F, FontStyle.Bold),
                ForeColor = AccGreen,
                BackColor = Color.FromArgb(30, 34, 46),
                BorderStyle = BorderStyle.None,
                Size = new Size(CONTENT_W - 62, 34),  // leave room for border + currency
                Location = new Point(48, 6),          // inset from left + top
                TextAlign = System.Windows.Forms.HorizontalAlignment.Right
            };

            amountWrap.Controls.Add(lblCurrency);
            amountWrap.Controls.Add(txtAmount);

           // Color amountBorderColor = AccGreen;

            amountWrap.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                pe.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

                var rect = new Rectangle(1, 1, amountWrap.Width - 3, amountWrap.Height - 3);

                // 1. Fill rounded background
                using (var bgPath = RoundedPath(rect, 8))
                using (var bgBrush = new SolidBrush(Color.FromArgb(30, 34, 46)))
                    pe.Graphics.FillPath(bgBrush, bgPath);

                // 2. Draw accent border (thicker when focused)
               // float borderWidth = txtAmount.Focused ? 2.5f : 1.8f;
               //// using var pen = new Pen(txtAmount.Focused ? amountBorderColor : Color.FromArgb(55, 60, 76), borderWidth);
               // using var borderPath = RoundedPath(rect, 8);
               // pe.Graphics.DrawPath(pen, borderPath);
            };

            txtAmount.Enter += (s, e) => amountWrap.Invalidate();
            txtAmount.Leave += (s, e) => amountWrap.Invalidate();

            dlg.Controls.Add(amountWrap);
            y = amountWrap.Bottom + 16;

            // ── Fill Exact Remaining ─────────────────────────────────────────────
            var btnExact = new Panel
            {
                Size = new Size(CONTENT_W, 34),
                Location = new Point(MARGIN, y),
                BackColor = Color.FromArgb(28, 31, 41),
                Cursor = Cursors.Hand
            };
            btnExact.Region = MakeRoundedRegion(btnExact.Size, 8);
            btnExact.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(Color.FromArgb(62, 68, 86), 1f);
                using var path = RoundedPath(new Rectangle(0, 0, btnExact.Width - 1, btnExact.Height - 1), 8);
                pe.Graphics.DrawPath(pen, path);
            };
            var lblExact = new Label
            {
                Text = "Fill Exact Remaining  (F7)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnExact.Controls.Add(lblExact);
            btnExact.MouseEnter += (s, e) => { btnExact.BackColor = Color.FromArgb(36, 40, 52); };
            btnExact.MouseLeave += (s, e) => { btnExact.BackColor = Color.FromArgb(28, 31, 41); };
            dlg.Controls.Add(btnExact);
            y = btnExact.Bottom + 16;

            // ── Balance pill ─────────────────────────────────────────────────────
            var lblBalance = new Label
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                BackColor = Color.FromArgb(40, 34, 20),
                AutoSize = false,
                Size = new Size(CONTENT_W, 34),
                Location = new Point(MARGIN, y),
                TextAlign = ContentAlignment.MiddleCenter
            };
            lblBalance.Region = MakeRoundedRegion(lblBalance.Size, 8);
            dlg.Controls.Add(lblBalance);
            y = lblBalance.Bottom + 18;

            // ── Confirm ──────────────────────────────────────────────────────────
            var btnConfirm = new Button
            {
                // Confirm button
                Text = "Confirm Payment  (F9)",
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccGreen,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(CONTENT_W, 46),
                Location = new Point(MARGIN, y),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            btnConfirm.FlatAppearance.BorderSize = 0;
            btnConfirm.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(AccGreen, 0.08f);
            btnConfirm.Region = MakeRoundedRegion(btnConfirm.Size, 10);
            dlg.Controls.Add(btnConfirm);
            y = btnConfirm.Bottom;

            dlg.ClientSize = new Size(W, y + MARGIN);
            dlg.Region = MakeRoundedRegion(dlg.ClientSize, 16);

            // ── Local logic ──────────────────────────────────────────────────────
            bool _suppressTextChanged = false;

            void RefreshTileVisuals()
            {
                foreach (var t in new[] { tileCash, tileUpi, tileCard })
                {
                    var arr = (object[])t.Tag;
                    var lblIcon = (Label)arr[0];
                    var lblLbl = (Label)arr[1];
                    var accent = (Color)arr[2];
                    bool active = (t == tileCash && localActive == "cash")
                               || (t == tileUpi && localActive == "upi")
                               || (t == tileCard && localActive == "card");
                    t.BackColor = active ? accent : Color.FromArgb(32, 36, 48);
                    lblIcon.ForeColor = active ? Color.White : accent;
                    lblLbl.ForeColor = active ? Color.White : TextMuted;
                }

                bool isBank = localActive == "upi";
                lblBankCaption.Visible = isBank;
                cmbBank.Visible = isBank;

                //amountBorderColor = localActive == "cash" ? AccGreen
                //                  : localActive == "upi" ? AccBlue
                //                  : AccPurple;
                //txtAmount.ForeColor = amountBorderColor;
                amountWrap.Invalidate();
            }

            void LoadAmountIntoTextbox()
            {
                decimal shown = localActive == "cash" ? localCash
                              : localActive == "upi" ? localUpi
                              : localCard;
                _suppressTextChanged = true;
                txtAmount.Text = shown > 0 ? shown.ToString("F2") : "";
                _suppressTextChanged = false;
            }

            void RefreshBalance()
            {
                decimal total = localCash + localUpi + localCard;
                decimal remaining = grandTotal - total;

                if (remaining > 0.001m)
                {
                    lblBalance.Text = $"Remaining {Fmt(remaining)}";
                    lblBalance.ForeColor = AccOrange;
                    lblBalance.BackColor = Color.FromArgb(50, 38, 18);
                    btnConfirm.Enabled = false;
                }
                else if (remaining < -0.001m)
                {
                    lblBalance.Text = $"Change {Fmt(-remaining)}";
                    lblBalance.ForeColor = AccGreen;
                    lblBalance.BackColor = Color.FromArgb(18, 55, 35);
                    btnConfirm.Enabled = true;
                }
                else
                {
                    lblBalance.Text = "✓ Fully Paid";
                    lblBalance.ForeColor = AccGreen;
                    lblBalance.BackColor = Color.FromArgb(18, 55, 35);
                    btnConfirm.Enabled = true;
                }
            }

            void SelectMethod(string method)
            {
                localActive = method;
                RefreshTileVisuals();
                LoadAmountIntoTextbox();
                txtAmount.Focus();
                txtAmount.SelectAll();
            }

            void CommitTypedAmount()
            {
                decimal.TryParse(txtAmount.Text, out decimal typed);
                if (typed < 0) typed = 0;

                // Bank / Card can never exceed what is still owed. Only Cash may overpay (gives change).
                if (localActive != "cash")
                {
                    decimal others = localActive == "upi" ? localCash + localCard
                                                          : localCash + localUpi;
                    decimal maxAllowed = Math.Max(0m, grandTotal - others);

                    if (typed > maxAllowed + 0.001m)
                    {
                        typed = maxAllowed;

                        _suppressTextChanged = true;
                        txtAmount.Text = typed > 0 ? typed.ToString("F2") : "";
                        txtAmount.SelectionStart = txtAmount.Text.Length;   // keep caret at the end
                        _suppressTextChanged = false;

                        string method = localActive == "upi" ? "Bank Transfer" : "Card";
                        ShowStatus($"⚠ {method} cannot exceed the remaining {Fmt(maxAllowed)}.", false);
                    }
                }

                if (localActive == "cash") localCash = typed;
                else if (localActive == "upi") localUpi = typed;
                else localCard = typed;

                RefreshBalance();
            }

            EventHandler tileCashClick = (s, e) => SelectMethod("cash");
            EventHandler tileUpiClick = (s, e) => SelectMethod("upi");
            EventHandler tileCardClick = (s, e) => SelectMethod("card");

            foreach (Control c in tileCash.Controls) c.Click += tileCashClick;
            tileCash.Click += tileCashClick;
            foreach (Control c in tileUpi.Controls) c.Click += tileUpiClick;
            tileUpi.Click += tileUpiClick;
            foreach (Control c in tileCard.Controls) c.Click += tileCardClick;
            tileCard.Click += tileCardClick;

            txtAmount.KeyPress += (s, e) =>
            {
                if (char.IsControl(e.KeyChar)) return;
                if (char.IsDigit(e.KeyChar)) return;
                if (e.KeyChar == '.' && !txtAmount.Text.Contains(".")) return;
                e.Handled = true;
            };

            txtAmount.TextChanged += (s, e) =>
            {
                if (_suppressTextChanged) return;
                CommitTypedAmount();
            };

            EventHandler exactClick = (s, e) =>
            {
                decimal others = localActive == "cash" ? localUpi + localCard
                                : localActive == "upi" ? localCash + localCard
                                : localCash + localUpi;
                decimal fill = Math.Max(0m, grandTotal - others);

                if (fill <= 0.001m)
                {
                    ShowAlert("Fully Paid",
                              "Already fully paid.\nNothing remaining to fill.",
                              AlertKind.Success,
                              dlg);                       // owner = the payment dialog
                    txtAmount.Focus();
                    txtAmount.SelectAll();
                    return;
                }

                _suppressTextChanged = true;
                txtAmount.Text = fill.ToString("F2");
                _suppressTextChanged = false;
                CommitTypedAmount();
            };
            btnExact.Click += exactClick;
            lblExact.Click += exactClick;

            btnConfirm.Click += (s, e) =>
            {
                if (localUpi > 0 && localBankAccount == null && _bankAccounts.Count > 0)
                {
                    ShowStatus("⛔ Please select a bank account for the Bank Transfer amount.", false);
                    cmbBank.Focus();
                    return;
                }

                // Non-cash portions must never exceed the grand total
                if (localUpi + localCard > grandTotal + 0.001m)
                {
                    ShowStatus("⛔ Bank + Card amount cannot exceed the total due.", false);
                    return;
                }

                confirmed = true;
                dlg.Close();
            };

            dlg.KeyDown += (s, e) =>
            {
                // Ctrl+Enter = confirm
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    if (btnConfirm.Enabled) btnConfirm.PerformClick();
                    return;
                }

                switch (e.KeyCode)
                {
                    case Keys.Escape:
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        dlg.Close();
                        break;

                    case Keys.F2:
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        SelectMethod("cash");
                        break;

                    case Keys.F3:
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        SelectMethod("upi");
                        break;

                    case Keys.F4:
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        SelectMethod("card");
                        break;

                    case Keys.F6:   // open bank dropdown
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        if (localActive != "upi") SelectMethod("upi");   // switch to Bank first so the combo is visible
                        if (cmbBank.Visible && cmbBank.Enabled && cmbBank.Items.Count > 0)
                        {
                            if (cmbBank.SelectedIndex < 0) cmbBank.SelectedIndex = 0;
                            cmbBank.Focus();
                            cmbBank.DroppedDown = true;
                        }
                        break;

                    case Keys.F7:
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        exactClick(null, EventArgs.Empty);
                        txtAmount.Focus();
                        txtAmount.SelectAll();
                        break;

                    case Keys.F9:   // confirm payment
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        if (btnConfirm.Enabled) btnConfirm.PerformClick();
                        break;
                }
            };

            txtAmount.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    if (btnConfirm.Enabled) btnConfirm.PerformClick();
                }
            };

            SelectMethod("cash");
            RefreshBalance();
            dlg.Shown += (s, e) => txtAmount.Focus();
            dlg.ShowDialog(this);

            if (confirmed)
            {
                _splitCash = localCash;
                _splitUpi = localUpi;
                _splitCard = localCard;
                _selectedBankAccount = localBankAccount;
                _selectedUpiMethodName = localBankAccount?.BankName ?? "Bank Transfer";
            }
            return confirmed;
        }
        private async Task<(List<string> failed, List<string> queued)> ReduceStockForCartAsync(string invNo)
        {
            var failedStockItems = new List<string>();
            var queuedStockItems = new List<string>();
            foreach (var item in _cart)
            {
                if (item.ItemId <= 0) { failedStockItems.Add($"{item.Name} (item id not resolved)"); continue; }
                decimal unitsPerPack = GetUnitsPerPackForCartItem(item);
                decimal qtyToReduce = item.Qty * unitsPerPack;
                string refKey = $"{invNo}-{item.ItemId}";
                bool ok = await ProcessSaleStockAsync(item.ItemId, _companyId, qtyToReduce, refKey).ConfigureAwait(true);
                if (!ok)
                {
                    bool queued = await QueueOfflineStockUpdateAsync(item.ItemId, _companyId, qtyToReduce).ConfigureAwait(true);
                    if (queued) queuedStockItems.Add(item.Name); else failedStockItems.Add(item.Name);
                }
            }
            return (failedStockItems, queuedStockItems);
        }
        private async void btnTenderSale_Click(object sender, EventArgs e)
        {
            if (_cart.Count == 0) { ShowStatus("Cart is empty.", false); return; }
            if (!EnsureShiftOpenForSale()) return;
            int saleShiftId = ShiftState.ShiftId;
            int saleShiftUserId = ShiftState.OpenedByUserId;



            if (_isTendering)
            {
                ShowStatus("⏳ Still processing the previous sale — please wait.", false);
                return;
            }

            _isTendering = true;

            if (btnTenderSale != null) btnTenderSale.Enabled = false;
            string originalBtnText = btnTenderSale?.Text ?? "✅  Tender Sale  (F1)";
            if (btnTenderSale != null) btnTenderSale.Text = "⏳  Processing…";
            this.Cursor = Cursors.WaitCursor;
            IDisposable busy = null;

            try
            {
                // ── Empty charge rows: user clicked "+ Add Charge" but never picked a charge ──
                int emptyChargeRows = _charges.Count(c => c.ChargesID <= 0);
                if (emptyChargeRows > 0)
                {
                    if (!ShowEmptyChargeConfirmDialog(emptyChargeRows))
                    {
                        ShowStatus("Sale not saved — select a charge or remove the empty row(s).", false);
                        return;                                   // finally{} re-enables the Save button
                    }

                    _charges.RemoveAll(c => c.ChargesID <= 0);
                    _chargesAllocated = false;
                    RefreshChargesButtonLabel();
                    RefreshCart();
                    UpdateTotals();
                }
                for (int i = 0; i < _charges.Count; i++)
                {
                    string chErr = ValidateCharge(_charges[i], i);
                    if (chErr != null) { ShowStatus("⛔ " + chErr, false); return; }
                }
                if (_charges.Count > 0 && !_chargesAllocated)
                {
                    ShowStatus("⛔ Please allocate charges before completing the sale (Charges → Allocate).", false);
                    return;
                }
                if (_deliveryDate.Date < DateTime.Today)
                {
                    ShowStatus("⛔ Delivery date cannot be in the past.", false);
                    return;
                }
                if (_isCreditSale && _selectedPaymentTerm == null)
                {
                    ShowStatus("⛔ Select a Payment Term for a credit sale.", false);
                    return;
                }
                // ── Final stock validation before tendering ─────────────────────────
                var overStockItems = new List<string>();
                bool hasOutOfStockItems = false;
                foreach (var item in _cart)
                {
                    decimal unitsPerPack = GetUnitsPerPackForCartItem(item);
                    decimal requestedBaseQty = item.Qty * unitsPerPack;

                    decimal available = await GetLiveAvailableStockAsync(
                        item.ItemId, excludeCartItemName: item.Name, excludeUom: item.UOM).ConfigureAwait(true);

                    if (requestedBaseQty > available)
                    {
                        hasOutOfStockItems = true;
                        decimal availableInThisUom = unitsPerPack > 0 ? Math.Floor(available / unitsPerPack) : available;
                        overStockItems.Add($"{item.Name} (have {availableInThisUom:F0} × {item.UOMName}, cart has {item.Qty:F0})");
                    }
                }

                if (overStockItems.Count > 0 && !POSAPP.Printer.StockSettings.AllowOutOfStockSale)
                {
                    ShowAlert("Insufficient Stock",
                        "The following items are out of stock or exceed available stock:\n\n" +
                        string.Join("\n", overStockItems) +
                        "\n\nAdjust the quantities, or enable \"Allow selling items even when out of stock\" in Settings → Printer Settings.",
                        AlertKind.Warning);
                    ShowStatus("⛔ Sale blocked — insufficient stock.", false);
                    return;
                }

                // ── NEW: bank account must be selected if a bank-transfer amount was entered ──
                decimal grandTotal = GrandTotal();

                if (_isCreditSale)
                {
                    // Credit sale — no payment popup, no shift/cash checks.
                    _splitCash = 0m; _splitUpi = 0m; _splitCard = 0m;
                    _selectedBankAccount = null;
                }
                else
                {
                    // Collect payment via the modern popup instead of the old on-screen numpad.
                    bool paymentOk = await ShowPaymentCollectionDialogAsync(grandTotal).ConfigureAwait(true);
                    if (!paymentOk)
                    {
                        ShowStatus("Payment cancelled.", false);
                        return;
                    }

                    if (_splitCash > 0 && !ShiftState.IsOpen)
                    {
                        ShowAlert("No Shift Open",
                            "No shift is open.\n\nOpen a shift via Float Entry (F8) before processing cash.",
                            AlertKind.Warning);
                        return;
                    }
                }
                busy = ShowBusy("Processing sale…");

                decimal splitSum = _isCreditSale ? 0m : _splitCash + _splitUpi + _splitCard;
                decimal change = _isCreditSale ? 0m : splitSum - grandTotal;

                var receiptData = PrepareReceiptData();
                receiptData.IsQuotation = false;

                string originalPendingNo = _currentPendingSourceKey ?? lblInvoiceNo.Text;
                string invNo = SalesRepository.NextInvoiceNo();
                receiptData.InvoiceNo = invNo;

                AddToRecentSales(invNo, grandTotal);

                string customer = string.IsNullOrWhiteSpace(_customerNameValue) ? DEFAULT_CUSTOMER_NAME : _customerNameValue;
                int customerId = _selectedCustomer?.CustomerID ?? 0;

                var soResult = await CreateSalesOrderFromCartAsync(invNo, customer, customerId, grandTotal).ConfigureAwait(true);
                if (!soResult.Success)
                {
                    ShowStatus("⚠ Sale saved locally, but Sales Order could not be created on server. Check connection.", false);
                }
                else if (_lastOrderQueuedOffline)
                {
                    ShowStatus($"📴 Sale completed offline — {invNo} will sync automatically.", true);
                }
                else
                {
                    // (legacy stock-processing block intentionally left commented out here — see below)
                }

                try
                {
                    await Task.Run(() =>
                    {
                        SalesRepository.ConsumeInvoiceNo();
                        SalesRepository.SaveSale(receiptData, _companyId);
                        StampShiftOnSale(invNo, saleShiftId, saleShiftUserId);
                    }).ConfigureAwait(true);

                    _ = LoadStockCacheAsync();   // fire-and-forget, non-blocking
                }
                catch (Exception ex) { ShowStatus("Sale save error: " + ex.Message, false); }


                if (PendingSalesOrderCache.Cache.ContainsKey(originalPendingNo))
                    PendingSalesOrderCache.Cache.Remove(originalPendingNo);

                // ══════════════════════════════════════════════════════════════════
                //  FIXED: stock is now ALWAYS reduced for a completed, non-offline
                //  sale (previously it only reduced when hasOutOfStockItems was true,
                //  which meant a normal sale with sufficient stock never called
                //  ReduceStockForCartAsync at all).
                // ══════════════════════════════════════════════════════════════════
                if (soResult.Success && !_lastOrderQueuedOffline && !string.IsNullOrWhiteSpace(soResult.SoNumber))
                {
                    // ── Always reduce stock for a completed, non-offline sale ──────────────
                    var (failedStockItems, queuedStockItems) = await ReduceStockForCartAsync(invNo);
                    if (failedStockItems.Count > 0)
                        ShowStatus("⚠ Stock NOT reduced on server for: " + string.Join(", ", failedStockItems), false);

                    if (queuedStockItems.Count > 0)
                        Debug.WriteLine("Stock updates queued for auto-sync: " + string.Join(", ", queuedStockItems));

                    if (hasOutOfStockItems)
                    {
                        // Over-stock sale allowed via StockSettings.AllowOutOfStockSale — SO saved,
                        // invoice intentionally withheld (insufficient stock at time of sale).
                        ShowStatus($"📦 Sales Order {soResult.SoNumber} saved — invoice withheld (insufficient stock).", true);
                        try { SalesRepository.MarkInvoicePaid(originalPendingNo); } catch { }
                        try { SalesRepository.MarkInvoicePaid(invNo); } catch { }
                    }
                    else
                    {
                        // ── Normal path: create + confirm SO Invoice, then post payment ────
                        var freshSo = await SalesOrderApi.GetSalesOrderBySoNumberAsync(soResult.SoNumber).ConfigureAwait(true);
                        int? postedInvoiceId = null;
                        bool invoiced = false;

                        if (freshSo != null)
                        {
                            var invoiceResult = await CreateAndConfirmSOInvoiceAsync(freshSo).ConfigureAwait(true);
                            invoiced = invoiceResult.Success;
                            postedInvoiceId = invoiceResult.InvoiceId;
                        }

                        if (!invoiced)
                        {
                            bool queued = await QueueOfflineSOInvoiceAsync(_companyId, soResult.SoNumber).ConfigureAwait(true);
                            ShowStatus(queued
                                ? $"📴 SO Invoice for {soResult.SoNumber} queued — will auto-post shortly."
                                : $"⚠ Could not create or queue SO Invoice for {soResult.SoNumber}. Create it manually.", queued);
                        }

                        // Credit sales never post a Customer Payment — invoice stays outstanding on account.
                        if (!_isCreditSale && invoiced && (_splitCash > 0 || _splitUpi > 0))
                        {
                            int? bankAccountId = _splitUpi > 0 ? _selectedBankAccount?.BankAccountID : (int?)null;

                            var savePayload = new SalesOrderApi.SaveCustomerPaymentPayload
                            {
                                CompanyId = _companyId,
                                CustomerId = customerId,
                                PaymentDate = DateTime.Now,
                                PaymentMethod = _splitUpi > 0 ? "Bank Transfer" : "Cash",
                                BankAccountId = bankAccountId ?? 0,
                                ReferenceNo = _splitUpi > 0 ? (_selectedBankAccount?.AccountNumber ?? "") : "",
                                CurrencyCode = _currencySymbol,
                                ExchangeRate = 1m,
                                Description = "POS Sale",
                                Comments = $"Auto-settled from POS invoice {soResult.SoNumber}",
                                PaymentStatus = "Draft",
                                CreatedBy = CurrentUser.UserInfo.UserID,
                                Settlements = new List<SalesOrderApi.CustomerPaymentSettlementDto>
                        {
                            new SalesOrderApi.CustomerPaymentSettlementDto
                            {
                                InvoiceID = postedInvoiceId ?? 0,
                                InvoiceNo = soResult.SoNumber,
                                InvoiceAmount = grandTotal,
                                AmountToSettle = _splitCash + _splitUpi,
                                RetentionAmount = 0m,
                                DiscountAmount = 0m,
                                WhtAmount = 0m
                            }
                        }
                            };

                            try
                            {
                                var saveResult = await SalesOrderApi.SaveCustomerPaymentAsync(savePayload).ConfigureAwait(true);
                                if (saveResult.Success && saveResult.PaymentId.HasValue)
                                {
                                    bool posted = await SalesOrderApi.PostCustomerPaymentAsync(
                                        saveResult.PaymentId.Value, CurrentUser.UserInfo.UserID, bankAccountId).ConfigureAwait(true);

                                    if (posted)
                                    {
                                        ShowStatus($"✓ {savePayload.PaymentMethod} payment {saveResult.PaymentNo} posted against {soResult.SoNumber}.", true);
                                    }
                                    else
                                    {
                                        // Saved but couldn't post — queue so it retries the post step only.
                                        bool queued = await QueueOfflineCustomerPaymentAsync(
                                            _companyId, soResult.SoNumber, savePayload, CurrentUser.UserInfo.UserID, bankAccountId).ConfigureAwait(true);
                                        ShowStatus(queued
                                            ? $"📴 {savePayload.PaymentMethod} payment saved but posting failed for {soResult.SoNumber} — queued to retry."
                                            : $"⚠ {savePayload.PaymentMethod} payment saved but posting failed for {soResult.SoNumber}.", queued);
                                    }
                                }
                                else
                                {
                                    // Couldn't even save — queue full save+post.
                                    bool queued = await QueueOfflineCustomerPaymentAsync(
                                        _companyId, soResult.SoNumber, savePayload, CurrentUser.UserInfo.UserID, bankAccountId).ConfigureAwait(true);
                                    ShowStatus(queued
                                        ? $"📴 Offline — {savePayload.PaymentMethod} payment for {soResult.SoNumber} queued, will sync automatically."
                                        : $"⚠ Could not save or queue {savePayload.PaymentMethod} payment for {soResult.SoNumber}.", queued);
                                }
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine("Auto payment: " + ex.Message);
                                bool queued = await QueueOfflineCustomerPaymentAsync(
                                    _companyId, soResult.SoNumber, savePayload, CurrentUser.UserInfo.UserID, bankAccountId).ConfigureAwait(true);
                                ShowStatus(queued
                                    ? $"📴 Offline — {savePayload.PaymentMethod} payment for {soResult.SoNumber} queued, will sync automatically."
                                    : "⚠ Could not auto-post payment. Settle manually in AR.", queued);
                            }
                        }

                        try { SalesRepository.MarkInvoicePaid(originalPendingNo); } catch { }
                        try { SalesRepository.MarkInvoicePaid(invNo); } catch { }
                    }
                }
                else
                {
                    try { SalesRepository.MarkInvoicePaid(originalPendingNo); } catch { }
                    try { SalesRepository.MarkInvoicePaid(invNo); } catch { }
                }


                ShiftState.RecordSale(_splitCash, change > 0 ? change : 0m, _splitUpi, _splitCard);
                RefreshFloatLabel();

                _wasCompletedFromPendingInvoice = _isPendingInvoiceMode;
                string postedInvoiceNo = !string.IsNullOrWhiteSpace(soResult.SoNumber) ? soResult.SoNumber : invNo;
                receiptData.InvoiceNo = postedInvoiceNo;

                _lastReceiptData = receiptData;
                _lastSaleWasPrinted = false;
                busy?.Dispose(); busy = null;

                bool wantsPrint = ShowPrintConfirmDialog(postedInvoiceNo, grandTotal);
                bool goToDashboard = false;

                if (wantsPrint)
                {
                    PrintReceiptDialog.Show(this, receiptData);
                    _lastSaleWasPrinted = PrintReceiptDialog.LastPrintWasSuccessful;
                    if (_lastSaleWasPrinted && CashDrawer.IsAvailable())
                    {
                        _ = Task.Run(() =>
                        {
                            var (drawerOk, drawerMsg) = CashDrawer.OpenAuto();
                            Debug.WriteLine(drawerOk ? "CashDrawer: " + drawerMsg : "CashDrawer FAILED: " + drawerMsg);
                            if (!drawerOk)
                                this.BeginInvoke(new Action(() => ShowStatus("⚠ " + drawerMsg, false)));
                        });
                    }
                    goToDashboard = true;                      // printed → back to dashboard
                }
                else
                {
                    _lastSaleWasPrinted = false;
                    ShowStatus($"✓ Sale {postedInvoiceNo} saved — not printed.", true);
                }

                ResetSale(generateNewInvoiceNo: true);          // always clear the screen
                DashboardEventBus.Notify();

                if (goToDashboard) ExitToDashboard();                // Yes, Print → dashboard
                else FocusSearchBox();                          // No, Thanks → stay on a fresh sale
            }
            finally
            {
                this.Cursor = Cursors.Default;
                _isTendering = false;
                if (btnTenderSale != null && !btnTenderSale.IsDisposed)
                {
                    btnTenderSale.Enabled = true;
                    btnTenderSale.Text = originalBtnText;
                }
            }
        }



        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            //// Offer reprint if last receipt was never printed
            //if (_lastReceiptData != null && !_lastSaleWasPrinted)
            //{
            //{
            //    var result = MessageBox.Show(
            //        $"Invoice {_lastReceiptData.InvoiceNo} was not printed.\n\nPrint before closing?",
            //        "⚠  Unprinted Receipt",
            //        MessageBoxButtons.YesNoCancel,
            //        MessageBoxIcon.Warning);

            //    if (result == DialogResult.Cancel)
            //    {
            //        e.Cancel = true;   // stay open
            //        return;
            //    }

            //    if (result == DialogResult.Yes)
            //        PrintReceiptDialog.Show(this, _lastReceiptData);
            //    // No = close without printing
            //}

            _scheduler?.Dispose();
            _hotItemsTooltip?.Dispose();
            base.OnFormClosing(e);
            _productSyncTimer?.Stop(); _productSyncTimer?.Dispose();
            _offlineOrderSyncTimer?.Stop(); _offlineOrderSyncTimer?.Dispose();
            _stockSyncTimer?.Stop(); _stockSyncTimer?.Dispose();
            _connectivityTimer?.Stop(); _connectivityTimer?.Dispose();
            _resizeDebounce?.Stop();
            _resizeDebounce?.Dispose();
            _resizeDebounce = null;
            CloseToast();
        }
        private void ShowReprintDialog()
        {
            if (_lastReceiptData == null) return;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(22, 26, 36),
                ClientSize = new Size(440, 320),
                ShowInTaskbar = false,
                KeyPreview = true
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 16);

            // ── Top accent bar (orange = warning) ─────────────────────────
            dlg.Controls.Add(new Panel
            {
                Size = new Size(440, 5),
                Location = Point.Empty,
                BackColor = AccOrange
            });

            // ── Warning icon circle ────────────────────────────────────────
            var iconPanel = new Panel
            {
                Size = new Size(64, 64),
                Location = new Point((440 - 64) / 2, 24),
                BackColor = Color.FromArgb(60, 45, 18)
            };
            iconPanel.Region = MakeRoundedRegion(iconPanel.Size, 32);
            iconPanel.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var f = new Font("Segoe UI Emoji", 24F);
                using var br = new SolidBrush(AccOrange);
                var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                pe.Graphics.DrawString("🖨", f, br,
                    new RectangleF(0, 0, iconPanel.Width, iconPanel.Height), sf);
            };
            dlg.Controls.Add(iconPanel);

            // ── Title ──────────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = "Reprint Last Receipt?",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Color.FromArgb(240, 245, 255),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(440, 32),
                Location = new Point(0, 100),
                TextAlign = ContentAlignment.MiddleCenter
            });
            dlg.Controls.Add(new Label
            {
                Text = "This invoice was not printed after the last sale.",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = Color.FromArgb(120, 130, 155),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(440, 22),
                Location = new Point(0, 134),
                TextAlign = ContentAlignment.MiddleCenter
            });

            // ── Info card ──────────────────────────────────────────────────
            var card = new Panel
            {
                Size = new Size(380, 82),
                Location = new Point(30, 164),
                BackColor = Color.FromArgb(30, 34, 48)
            };
            card.Region = MakeRoundedRegion(card.Size, 10);
            card.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(Color.FromArgb(50, 55, 78), 1f);
                using var path = RoundedPath(new Rectangle(0, 0, card.Width - 1, card.Height - 1), 10);
                pe.Graphics.DrawPath(pen, path);
            };

            void AddRow(string label, string value, Color valColor, int y)
            {
                card.Controls.Add(new Label
                {
                    Text = label,
                    Font = new Font("Segoe UI", 8.5F),
                    ForeColor = Color.FromArgb(110, 120, 145),
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(130, 26),
                    Location = new Point(16, y),
                    TextAlign = ContentAlignment.MiddleLeft
                });
                card.Controls.Add(new Label
                {
                    Text = value,
                    Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                    ForeColor = valColor,
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(220, 26),
                    Location = new Point(148, y),
                    TextAlign = ContentAlignment.MiddleRight
                });
            }

            var d = _lastReceiptData;
            AddRow("Invoice No", d.InvoiceNo, Color.FromArgb(99, 179, 255), 10);
            AddRow("Customer", d.CustomerName, Color.FromArgb(200, 210, 230), 36);
            AddRow("Total", Fmt(d.GrandTotal), TextGreen, 62);

            dlg.Controls.Add(card);

            // ── Buttons ────────────────────────────────────────────────────
            var btnPrint = new Button
            {
                Text = "🖨  Print Now",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccOrange,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(186, 42),
                Location = new Point(30, 262),
                Cursor = Cursors.Hand
            };
            btnPrint.FlatAppearance.BorderSize = 0;
            btnPrint.Region = MakeRoundedRegion(btnPrint.Size, 10);
            btnPrint.MouseEnter += (s, e) => btnPrint.BackColor = ControlPaint.Dark(AccOrange, 0.1f);
            btnPrint.MouseLeave += (s, e) => btnPrint.BackColor = AccOrange;
            btnPrint.Click += (s, e) =>
            {
                dlg.Close();
                PrintReceiptDialog.Show(this, _lastReceiptData);
                _lastSaleWasPrinted = true;
            };

            var btnSkip = new Button
            {
                Text = "Skip",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(186, 42),
                Location = new Point(224, 262),
                Cursor = Cursors.Hand
            };
            btnSkip.FlatAppearance.BorderSize = 0;
            btnSkip.Region = MakeRoundedRegion(btnSkip.Size, 10);
            btnSkip.Click += (s, e) =>
            {
                _lastSaleWasPrinted = true;   // suppress future prompts for this sale
                dlg.Close();
            };

            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; btnPrint.PerformClick(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; btnSkip.PerformClick(); }
            };

            dlg.Controls.AddRange(new Control[] { btnPrint, btnSkip });
            dlg.Shown += (s, e) => btnPrint.Focus();
            dlg.ShowDialog(this);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  PRINT CONFIRMATION — styled Yes/No popup, shown AFTER the sale/invoice
        //  has been fully posted to the server.
        // ══════════════════════════════════════════════════════════════════════
        private bool ShowPrintConfirmDialog(string invoiceNo, decimal total)
        {
            bool result = false;

            var dlg = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(22, 26, 36),
                ClientSize = new Size(440, 320),
                ShowInTaskbar = false,
                KeyPreview = true
            };
            dlg.Region = MakeRoundedRegion(dlg.Size, 16);

            // ── Top accent bar (green = success) ──────────────────────────────
            dlg.Controls.Add(new Panel
            {
                Size = new Size(440, 5),
                Location = Point.Empty,
                BackColor = AccGreen
            });

            // ── Success icon circle ─────────────────────────────────────────────
            var iconPanel = new Panel
            {
                Size = new Size(64, 64),
                Location = new Point((440 - 64) / 2, 24),
                BackColor = Color.FromArgb(18, 55, 35)
            };
            iconPanel.Region = MakeRoundedRegion(iconPanel.Size, 32);
            iconPanel.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var f = new Font("Segoe UI Emoji", 24F);
                using var br = new SolidBrush(AccGreen);
                var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                pe.Graphics.DrawString("✅", f, br,
                    new RectangleF(0, 0, iconPanel.Width, iconPanel.Height), sf);
            };
            dlg.Controls.Add(iconPanel);

            // ── Title ──────────────────────────────────────────────────────────
            dlg.Controls.Add(new Label
            {
                Text = "Sale Completed",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Color.FromArgb(240, 245, 255),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(440, 32),
                Location = new Point(0, 100),
                TextAlign = ContentAlignment.MiddleCenter
            });
            dlg.Controls.Add(new Label
            {
                Text = "Would you like to print the invoice now?",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = Color.FromArgb(120, 130, 155),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(440, 22),
                Location = new Point(0, 134),
                TextAlign = ContentAlignment.MiddleCenter
            });

            // ── Info card ──────────────────────────────────────────────────────
            var card = new Panel
            {
                Size = new Size(380, 60),
                Location = new Point(30, 164),
                BackColor = Color.FromArgb(30, 34, 48)
            };
            card.Region = MakeRoundedRegion(card.Size, 10);
            card.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(Color.FromArgb(50, 55, 78), 1f);
                using var path = RoundedPath(new Rectangle(0, 0, card.Width - 1, card.Height - 1), 10);
                pe.Graphics.DrawPath(pen, path);
            };

            void AddRow(string label, string value, Color valColor, int y)
            {
                card.Controls.Add(new Label
                {
                    Text = label,
                    Font = new Font("Segoe UI", 8.5F),
                    ForeColor = Color.FromArgb(110, 120, 145),
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(130, 26),
                    Location = new Point(16, y),
                    TextAlign = ContentAlignment.MiddleLeft
                });
                card.Controls.Add(new Label
                {
                    Text = value,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                    ForeColor = valColor,
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Size = new Size(220, 26),
                    Location = new Point(148, y),
                    TextAlign = ContentAlignment.MiddleRight
                });
            }

            AddRow("Invoice No", invoiceNo, Color.FromArgb(99, 179, 255), 8);
            AddRow("Total", Fmt(total), TextGreen, 34);

            dlg.Controls.Add(card);

            // ── Buttons ───────────────────────────────────────────────────────
            var btnYes = new Button
            {
                Text = "🖨  Yes, Print",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = AccGreen,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(186, 42),
                Location = new Point(30, 246),
                Cursor = Cursors.Hand
            };
            btnYes.FlatAppearance.BorderSize = 0;
            btnYes.Region = MakeRoundedRegion(btnYes.Size, 10);
            btnYes.MouseEnter += (s, e) => btnYes.BackColor = ControlPaint.Dark(AccGreen, 0.1f);
            btnYes.MouseLeave += (s, e) => btnYes.BackColor = AccGreen;
            btnYes.Click += (s, e) => { result = true; dlg.Close(); };

            var btnNo = new Button
            {
                Text = "No, Skip",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = Color.FromArgb(44, 48, 60),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(186, 42),
                Location = new Point(224, 246),
                Cursor = Cursors.Hand
            };
            btnNo.FlatAppearance.BorderSize = 0;
            btnNo.Region = MakeRoundedRegion(btnNo.Size, 10);
            btnNo.MouseEnter += (s, e) => btnNo.BackColor = Color.FromArgb(56, 60, 74);
            btnNo.MouseLeave += (s, e) => btnNo.BackColor = Color.FromArgb(44, 48, 60);
            btnNo.Click += (s, e) => { result = false; dlg.Close(); };

            dlg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; btnYes.PerformClick(); }
                if (e.KeyCode == Keys.Escape) { e.Handled = true; btnNo.PerformClick(); }
            };

            dlg.Controls.AddRange(new Control[] { btnYes, btnNo });
            dlg.Shown += (s, e) => btnYes.Focus();
            dlg.ShowDialog(this);   // blocks until Yes/No clicked

            return result;
        }


        //private void btnCancelSale_Click(object sender, EventArgs e)
        //{
        //    // If cart is empty but we have an unprinted last sale — offer reprint
        //    if (_cart.Count == 0)
        //    {
        //        if (_lastReceiptData != null && !_lastSaleWasPrinted)
        //            ShowReprintDialog();
        //        return;
        //    }

        //    if (MessageBox.Show("Cancel this sale?", "Confirm",
        //        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
        //        ResetSale();
        //}

        private void ResetSale(bool generateNewInvoiceNo = true)
        {
            bool comingFromPending = _wasCompletedFromPendingInvoice;
            _wasCompletedFromPendingInvoice = false;

            _cart.Clear();
            _splitCash = 0m; _splitUpi = 0m; _splitCard = 0m; _numpadBuffer = "";
            _charges.Clear();
            _chargesAllocated = false;
            RefreshChargesButtonLabel();
            _selectedUpiMethodName = "Bank Transfer";
            _selectedBankAccount = null;
            _isCreditSale = false;
            RefreshSaleTypeToggleVisual();

            //if (!string.IsNullOrWhiteSpace(lblInvoiceNo.Text))
            //    PendingSalesOrderCache.Cache.Remove(lblInvoiceNo.Text);

            _isPendingInvoiceMode = false;
            _taxAlreadyIncluded = false;

            // ── Customer: reset to default, keep the dropdown visible ──
            _customerNameValue = "";
            _customerAddressValue = "";
            _customerVatValue = "";
            _customerDiscountPct = 0m;

            if (_cmbCustomer != null)
            {
                _cmbCustomer.Visible = true;      // was false
                _cmbCustomer.Enabled = true;

                var defaultCustomer = _customersList.FirstOrDefault(c =>
                        c.CustomerCode.Equals(DEFAULT_CUSTOMER_CODE, StringComparison.OrdinalIgnoreCase))
                    ?? _customersList.FirstOrDefault(c =>
                        c.CustomerName.Equals("Walk-in", StringComparison.OrdinalIgnoreCase))
                    ?? _customersList.FirstOrDefault();

                if (defaultCustomer != null)
                {
                    _cmbCustomer.SelectedItem = defaultCustomer;
                    _selectedCustomer = defaultCustomer;
                    _customerNameValue = defaultCustomer.CustomerName;
                    _customerAddressValue = defaultCustomer.Address;
                }
            }

            SetDeliveryDate(DateTime.Today);
            SelectPaymentTermById(_selectedCustomer?.PaymentTermID ?? 0);

            if (txtSearch != null) txtSearch.Enabled = true;
            if (_searchWrapper != null) { _searchWrapper.Enabled = true; _searchWrapper.BackColor = InputBg; }
            if (_barcodeWrapper != null) { _barcodeWrapper.Enabled = true; _barcodeWrapper.BackColor = InputBg; }
            if (nudDiscount != null) nudDiscount.Enabled = true;
            if (panelHotItems != null) { panelHotItems.Enabled = true; panelHotItems.BackColor = PanelDark; }

            lblUpiTitle.Text = "Bank Transfer";
            lblUpiTitle.ForeColor = TextMuted;

            // ── Search boxes: empty, no placeholder text written back ──
            txtCustomer.Text = "";
            txtCustomer.ForeColor = TextWhite;
            txtSearch.Text = "";
            txtSearch.ForeColor = TextWhite;

            listSearchResults.Visible = false;
            HideCustomerDropdown();
            nudDiscount.Value = _defaultDiscountPct;
            RefreshCart();
            UpdateTotals();
            _chargesAllocated = false;
            RefreshChargesButtonLabel();

            //if (generateNewInvoiceNo)
            //    lblInvoiceNo.Text = SalesRepository.NextInvoiceNo();

            SetActiveSplit("cash");
            _isPendingInvoiceMode = false;
            SetD365Mode(_useD365);

            if (!comingFromPending && _catalog?.Count > 0)
            {
                BuildHotItems();
                BuildAutocomplete();
            }

            if (lblSplitBalance != null)
            {
                lblSplitBalance.Visible = false;
                lblSplitBalance.ForeColor = TextMuted;
            }

            if (ShiftState.IsOpen && ShiftState.CurrentFloat < 50)
                ShowStatus($"⚠ Float low: {Fmt(ShiftState.CurrentFloat)} — open Float Entry (F8).", false);

            FocusSearchBox();
        }

        private void ShowStatus(string msg, bool ok)
        {
            if (lblStatus.IsDisposed) return;
            if (lblStatus.InvokeRequired)
            {
                lblStatus.BeginInvoke(new Action(() => ShowStatus(msg, ok)));
                return;
            }

            lblStatus.Text = msg;
            lblStatus.ForeColor = ok ? TextGreen : AccRed;

            if (!ok) ShowToast(msg, isError: true);   // every warning/error pops up
        }

        // ══════════════════════════════════════════════════════════════════════
        //  PAINT / TITLE BAR
        // ══════════════════════════════════════════════════════════════════════
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BgDark);
        }

        private void panelHeader_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.Clear(Color.FromArgb(20, 30, 50));
            using (var pen = new Pen(Border, 1f))
                e.Graphics.DrawLine(pen, 0, panelHeader.Height - 1, panelHeader.Width, panelHeader.Height - 1);
        }

        private void PaintDarkCard(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender; var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BgDark);                       // corners blend into the page
            using (var fill = new SolidBrush(PanelDark))
            using (var pen = new Pen(Border, 1f))
            using (var path = RoundedPath(new Rectangle(1, 1, p.Width - 3, p.Height - 3), 10))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
        }

        private void panelFooterBar_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.Clear(Color.FromArgb(20, 30, 50));
            using (var pen = new Pen(Border, 1f))
                e.Graphics.DrawLine(pen, 0, 0, panelFooterBar.Width, 0);
        }

        private void RepositionTitleButtons()
        {
            if (panelHeader == null || panelHeader.IsDisposed) return;
            if (this.IsDisposed || !this.IsHandleCreated) return;

            try
            {
                int w = panelHeader.Width;
                btnClose.Location = new Point(w - 46, 0);
                btnMax.Location = new Point(w - 92, 0);
                btnMin.Location = new Point(w - 138, 0);

                if (lblShortcuts != null)
                {
                    int maxLblRight = btnMin.Left - 10;
                    lblShortcuts.MaximumSize = new Size(Math.Max(100, maxLblRight - lblShortcuts.Left), 20);
                }

                // ── Search box: start at the center panel's left edge, stop before Min/Max/Close ──
                Control searchCtl = (Control)_searchWrapper ?? txtSearch;
                if (searchCtl != null && !searchCtl.IsDisposed && panelCentre != null)
                {
                    const int MIN_W = 140;
                    const int GAP = 12;

                    int rightEdge = btnMin.Left - GAP;
                    int minLeft = (lblInvoiceNo != null ? lblInvoiceNo.Right + 24 : 120);

                    // left edge of the center panel, in header coordinates
                    int centreLeft = panelHeader.PointToClient(panelCentre.PointToScreen(Point.Empty)).X;

                    int left = Math.Max(centreLeft, minLeft);
                    int newW = Math.Min(panelCentre.Width, rightEdge - left);   // same width as the cart panel

                    if (newW < MIN_W)                                           // very narrow window
                    {
                        newW = MIN_W;
                        left = Math.Max(minLeft, rightEdge - MIN_W);
                    }

                    searchCtl.SetBounds(left, searchCtl.Top, newW, searchCtl.Height);

                    if (searchCtl == _searchWrapper)
                    {
                        txtSearch.Width = Math.Max(40, _searchWrapper.Width - 26 - 10);
                        _searchWrapper.Region?.Dispose();
                        _searchWrapper.Region = MakeRoundedRegion(_searchWrapper.Size, 8);
                        _searchWrapper.Invalidate();
                    }

                    if (lblSearchHeader != null) lblSearchHeader.Visible = false;
                    if (lblSearchSep != null) lblSearchSep.Left = Math.Max(minLeft - 16, left - 18);

                    RepositionSearchResults();
                }
            }
            catch (ObjectDisposedException) { }
        }

        private void panelHeader_Resize(object sender, EventArgs e) => RepositionTitleButtons();
        private void panelHeader_DoubleClick(object sender, EventArgs e) => btnMax_Click(sender, e);
        private void btnClose_Click(object sender, EventArgs e)
        {
            ExitToDashboard();
        }
        private void btnMin_Click(object sender, EventArgs e) => this.WindowState = FormWindowState.Minimized;
        private void btnMax_Click(object sender, EventArgs e)
        {
            this.WindowState = this.WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal : FormWindowState.Maximized;
            btnMax.Text = this.WindowState == FormWindowState.Maximized ? "❐" : "□";
            RepositionTitleButtons();
        }

        private void btnClose_MouseEnter(object sender, EventArgs e) => btnClose.BackColor = Color.FromArgb(196, 30, 58);
        private void btnClose_MouseLeave(object sender, EventArgs e) => btnClose.BackColor = Color.FromArgb(20, 30, 50);
        private void btnMax_MouseLeave(object sender, EventArgs e) => btnMax.BackColor = Color.FromArgb(20, 30, 50);
        private void btnMin_MouseLeave(object sender, EventArgs e) => btnMin.BackColor = Color.FromArgb(20, 30, 50);
        private void btnMax_MouseEnter(object sender, EventArgs e) => btnMax.BackColor = Color.FromArgb(55, 62, 78);
 
        private void btnMin_MouseEnter(object sender, EventArgs e) => btnMin.BackColor = Color.FromArgb(55, 62, 78);
      
        private void panelHeader_MouseDown(object sender, MouseEventArgs e)
        { _drag = true; _dragCursor = Cursor.Position; _dragForm = this.Location; }
        private void panelHeader_MouseMove(object sender, MouseEventArgs e)
        { if (_drag) this.Location = Point.Add(_dragForm, new Size(Point.Subtract(Cursor.Position, new Size(_dragCursor)))); }
        private void panelHeader_MouseUp(object sender, MouseEventArgs e) => _drag = false;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (panelHeader != null) RepositionTitleButtons();
            RepositionDropdown();
            RepositionSearchResults();
        }


        // ══════════════════════════════════════════════════════════════════════
        //  HELPERS
        // ══════════════════════════════════════════════════════════════════════
        private Region MakeRoundedRegion(Size size, int r) =>
            new Region(RoundedPath(new Rectangle(0, 0, size.Width, size.Height), r));

        private GraphicsPath RoundedPath(Rectangle rect, int r)
        {
            int d = r * 2;
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _scheduler?.Dispose();
            _hotItemsTooltip?.Dispose();
            _productSyncTimer?.Stop(); _productSyncTimer?.Dispose();
            _offlineOrderSyncTimer?.Stop(); _offlineOrderSyncTimer?.Dispose();
            _stockSyncTimer?.Stop(); _stockSyncTimer?.Dispose();
            _connectivityTimer?.Stop(); _connectivityTimer?.Dispose();
            _resizeDebounce?.Stop();
            _resizeDebounce?.Dispose();
            _resizeDebounce = null;
            CloseToast();

            base.OnFormClosed(e);   // ← this is the fix
        }
      

        private void ExitToDashboard()
        {
            DashboardEventBus.Notify();

            if (IsEmbedded && ExitRequested != null)
                ExitRequested(this, EventArgs.Empty);   // host swaps back to the dashboard view
            else
                this.Close();
        }
        // ══════════════════════════════════════════════════════════════════════
        //  SEARCH RESULTS — OWNER-DRAW (modern dark dropdown)
        // ══════════════════════════════════════════════════════════════════════
        private void listSearchResults_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= listSearchResults.Items.Count) return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool hot = (e.State & DrawItemState.HotLight) != 0;
            bool active = selected || hot;

            // ── Row background ─────────────────────────────────────────────
            Color rowBg = active ? Color.FromArgb(45, 110, 255)
                        : e.Index % 2 == 0 ? Color.FromArgb(30, 34, 46)
                                           : Color.FromArgb(36, 40, 54);
            using (var bgBrush = new SolidBrush(rowBg))
                g.FillRectangle(bgBrush, e.Bounds);

            if (active)
            {
                using var accentBrush = new SolidBrush(Color.FromArgb(99, 179, 255));
                g.FillRectangle(accentBrush, new Rectangle(e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height));
            }

            // ── Parse "Name — P 75.00  ✅ 635" ─────────────────────────────
            string fullText = listSearchResults.Items[e.Index].ToString();
            string[] parts = fullText.Split(new[] { " — " }, StringSplitOptions.None);
            string name = parts[0].Trim();
            string price = "", stockNum = "";
            Color stockColor = AccGreen;

            if (parts.Length > 1)
            {
                string rest = parts[1].Trim();
                int gap = rest.IndexOf("  ", StringComparison.Ordinal);
                if (gap >= 0)
                {
                    price = rest.Substring(0, gap).Trim();
                    string st = rest.Substring(gap + 2).Trim();          // e.g. "✅ 635"
                    int sp = st.LastIndexOf(' ');
                    stockNum = sp >= 0 ? st.Substring(sp + 1) : st;
                    string icon = sp >= 0 ? st.Substring(0, sp) : "";
                    stockColor = icon.Contains("❌") ? AccRed
                               : icon.Contains("⚠") ? AccOrange
                               : AccGreen;
                }
                else price = rest;
            }

            using var noWrap = new StringFormat(StringFormatFlags.NoWrap)
            {
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter
            };
            using var noWrapRight = new StringFormat(StringFormatFlags.NoWrap)
            {
                Alignment = StringAlignment.Far,
                LineAlignment = StringAlignment.Center
            };

            // ── Column layout (right to left) ──────────────────────────────
            const int RIGHT_PAD = 10, STOCK_W = 60, COL_GAP = 8, NAME_MIN_W = 60;
            int right = e.Bounds.Right - RIGHT_PAD;

            // Stock column (fixed width so every row lines up)
            var stockRect = new RectangleF(right - STOCK_W, e.Bounds.Y, STOCK_W, e.Bounds.Height);
            right -= STOCK_W + COL_GAP;

            // Price column (measured so large prices never get clipped)
            using var priceFont = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            float priceW = Math.Max(70f, g.MeasureString(price, priceFont).Width + 6f);
            var priceRect = new RectangleF(right - priceW, e.Bounds.Y, priceW, e.Bounds.Height);
            right -= (int)priceW + COL_GAP;

            // ── Search icon ────────────────────────────────────────────────
            using (var iconFont = new Font("Segoe UI Emoji", 9F))
            using (var iconBrush = new SolidBrush(active ? Color.White : Color.FromArgb(59, 130, 246)))
                g.DrawString("🔍", iconFont, iconBrush,
                    new RectangleF(e.Bounds.X + 6, e.Bounds.Y, 22, e.Bounds.Height),
                    new StringFormat { LineAlignment = StringAlignment.Center });

            // ── Product name (takes all remaining space, ellipsis if too long) ──
            float nameX = e.Bounds.X + 32;
            float nameW = Math.Max(NAME_MIN_W, right - nameX);
            using (var nameFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (var nameBrush = new SolidBrush(active ? Color.White : Color.FromArgb(220, 228, 245)))
                g.DrawString(name, nameFont, nameBrush,
                    new RectangleF(nameX, e.Bounds.Y, nameW, e.Bounds.Height), noWrap);

            // ── Price ──────────────────────────────────────────────────────
            if (price.Length > 0)
            {
                using var priceBrush = new SolidBrush(active ? Color.FromArgb(180, 255, 200)
                                                             : Color.FromArgb(52, 211, 153));
                g.DrawString(price, priceFont, priceBrush, priceRect, noWrapRight);
            }

            // ── Stock: coloured dot + count (no emoji, so it never wraps/overlaps) ──
            if (stockNum.Length > 0)
            {
                Color c = active ? Color.White : stockColor;
                using (var dotBrush = new SolidBrush(c))
                    g.FillEllipse(dotBrush, stockRect.X + 4, e.Bounds.Y + (e.Bounds.Height - 8) / 2f, 8, 8);

                using var stockFont = new Font("Segoe UI", 8.5F, FontStyle.Bold);
                using var stockBrush = new SolidBrush(c);
                g.DrawString(stockNum, stockFont, stockBrush,
                    new RectangleF(stockRect.X + 14, stockRect.Y, stockRect.Width - 14, stockRect.Height),
                    noWrapRight);
            }

            // ── Bottom separator ───────────────────────────────────────────
            if (!selected)
            {
                using var sepPen = new Pen(Color.FromArgb(45, 50, 68), 1f);
                g.DrawLine(sepPen, e.Bounds.Left + 32, e.Bounds.Bottom - 1,
                                   e.Bounds.Right - 8, e.Bounds.Bottom - 1);
            }
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  DTOs
    // ══════════════════════════════════════════════════════════════════════════
    public class CompanySettingsDto
    {
        public string CurrencySymbol { get; set; } = "";
        public int CurrencyId { get; set; } = 1;
        public decimal DefaultDiscountPct { get; set; } = 0m;
        public decimal TaxRate { get; set; } = 8m;
        public string CompanyName { get; set; } = "";
    }

    public class ItemDto
    {
        public int ItemID { get; set; }
        public int CompanyID { get; set; }
        public string SKU { get; set; }
        public string ItemName { get; set; }
        public int BaseUOM { get; set; }
        public int Department { get; set; }
        public int Category { get; set; }
        public int SubCategory { get; set; }
        public bool IsPackSizeEnabled { get; set; }
        public bool IsBatchEnabled { get; set; }
        public bool IsSerialNoEnabled { get; set; }
        public bool IsLotNoEnabled { get; set; }
        public decimal CostPrice { get; set; }
        public decimal SellingPrice { get; set; }
        public int PurchaseTax { get; set; }
        public int SalesTax { get; set; }
        public string BarCode { get; set; }
        public bool Status { get; set; }
    }

    public class PaymentMethodDto
    {
        public int PaymentMethodID { get; set; }
        public string PayMethodShort { get; set; }
        public string PayMethodDescription { get; set; }
        public int CurrencyID { get; set; }
        public bool Status { get; set; }
        public string Name => PayMethodShort;
        public string Description => PayMethodDescription;
        public string Icon { get; set; } = "💳";
    }

    public class ApiResponse<T>
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; }
        public T? Data { get; set; }
    }

    public class CurrencyDto
    {
        public int CurrencyID { get; set; }
        public string CurrencyName { get; set; }
        public string CurrencySymbol { get; set; }
        public string CurrencyCode { get; set; } = "";   // NEW
    }

    public class AuthRoleDto
    {
        public string Username { get; set; }
        public string Role { get; set; }
        public bool IsActive { get; set; }
    }

    /// <summary>
    /// Used to serialize/deserialize cart items for pending invoice storage.
    /// </summary>
    public class CartItemDto
    {
        public string Name { get; set; }
        public decimal OriginalPrice { get; set; }
        public decimal Price { get; set; }
        public decimal Qty { get; set; }
        public decimal DiscountPct { get; set; }
        public string Barcode { get; set; }
        public int UOM { get; set; } = 1;          // ← ADDED
        public string UOMName { get; set; } = "";
    }
    public class CustomerListDto
    {
        [JsonPropertyName("isSuccess")] public bool IsSuccess { get; set; }
        [JsonPropertyName("data")] public List<CustomerFullDto> Data { get; set; } = new();
    }

    public class CustomerFullDto
    {
        [JsonPropertyName("customerID")] public int CustomerID { get; set; }
        [JsonPropertyName("customerCode")] public string CustomerCode { get; set; } = "";
        [JsonPropertyName("customerName")] public string CustomerName { get; set; } = "";
        [JsonPropertyName("address")] public string Address { get; set; } = "";
        [JsonPropertyName("city")] public string City { get; set; } = "";
        [JsonPropertyName("country")] public string Country { get; set; } = "";
        [JsonPropertyName("mobile")] public string Mobile { get; set; } = "";
        [JsonPropertyName("email")] public string Email { get; set; } = "";
        [JsonPropertyName("status")] public bool Status { get; set; }
        [JsonPropertyName("paymentTermID")] public int PaymentTermID { get; set; }
    }

    public class TaxDto
    {
        [JsonPropertyName("taxid")] public int TaxId { get; set; }
        [JsonPropertyName("taxCode")] public string TaxCode { get; set; } = "";
        [JsonPropertyName("taxPercentage")] public decimal TaxPercentage { get; set; }
    }
    public class UomDto
    {
        [JsonPropertyName("uomid")] public int UomId { get; set; }
        [JsonPropertyName("uomDescription")] public string UomDescription { get; set; } = "";
        [JsonPropertyName("unitsPerPack")] public int UnitsPerPack { get; set; } = 1;   // ← NEW
        [JsonPropertyName("retailPrice")] public decimal RetailPrice { get; set; } = 0m; // ← NEW
    }
    public class SaleCharge
    {
        public int ChargesID { get; set; }
        public string ChargesName { get; set; } = "";
        public decimal Amount { get; set; }            // entered, in CurrencyID
        public int CurrencyID { get; set; }
        public decimal CompanyAmount { get; set; }     // converted to company currency
        public int Type { get; set; } = 1;             // 1 Fixed, 2 ByQty, 3 Equally
        public int ApplyTo { get; set; } = 2;          // 1 Vendor (record only), 2 Company (allocated)
    }
    public class PaymentTermDto
    {
        public int PaymentTermID { get; set; }
        public string Description { get; set; } = "";
        public override string ToString() => Description;
    }

}




