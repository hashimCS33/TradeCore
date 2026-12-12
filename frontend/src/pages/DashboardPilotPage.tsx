import * as React from 'react';
import { CheckCircle2, FileText, X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Toast } from '@/components/ui/toast';
import { ApiError, apiClient, type AuthUserDto } from '@/lib/apiClient';
import { parseNormalizedNumber } from '@/lib/digits';
import { formatMoney } from '@/lib/format';
import { createLatestGuard } from '@/lib/latestOnly';
import type { StocktakeDrafts } from '@/lib/stocktakeDraft';
import {
  canCreateSalesOrReceipts,
  canViewPurchasesHub,
  canViewSalesHub,
  getSalesTabIds,
} from '@/lib/rbac';
import {
  apiArchiveCustomer,
  apiArchiveProduct,
  apiArchiveSupplier,
  apiCreateCustomer,
  apiCreateProduct,
  apiCreatePurchase,
  apiCreateSale,
  apiCreateSupplier,
  apiPurchaseAction,
  apiRecordReceipt,
  apiRecordSupplierPayment,
  apiReturnSale,
  apiApproveStocktake,
  apiSubmitStocktake,
  apiTransferStock,
  apiUpdateCustomer,
  apiUpdateProduct,
  apiUpdateSupplier,
  fetchCustomerStatement,
  fetchOperationalReports,
  fetchSalesInvoicePrint,
  fetchWorkspaceSnapshot,
  type LiveWorkspaceSnapshot,
  type SalesProfitPeriod,
} from '@/lib/tradeApi';
import { cn } from '@/lib/utils';
import { SignInView } from '@/pages/SignInView';
import type {
  Currency,
  LedgerFilterTab,
  NavSectionId,
  PurchasesSubTab,
  SalesSubTab,
  UiStateMode,
  WarehouseStockSummary,
} from '@/types/trade';

function formatApiError(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.problem.errors) {
      const first = Object.values(err.problem.errors).flat()[0];
      if (first) return first;
    }
    if (err.status === 403) {
      return err.problem.detail ?? 'ليس لديك الصلاحية الكافية لتنفيذ هذا الإجراء حسب دورك الوظيفي.';
    }
    if (err.status === 401) {
      return err.problem.detail ?? 'انتهت الجلسة أو يرجى تسجيل الدخول مجدداً.';
    }
    return err.problem.detail ?? err.problem.title ?? 'حدث خطأ في الاتصال بالخادم.';
  }
  return 'تعذر الاتصال بالخادم. تحقق من تشغيل واجهة API.';
}

const loadLanding = () => import('@/pages/LandingPageView');
const loadWorkspaceUi = () => import('@/pages/workspace');
const LandingPageView = React.lazy(() => loadLanding().then((m) => ({ default: m.LandingPageView })));

// Start the chunk for this address now, alongside the session check rather than after it.
if (typeof window !== 'undefined') {
  const path = window.location.pathname;
  if (path === '/') void loadLanding().catch(() => undefined);
  if (path === '/app') void loadWorkspaceUi().catch(() => undefined);
}

function readCurrentPath(): string {
  if (typeof window === 'undefined') return '/';
  return window.location.pathname || '/';
}

function navigatePath(path: string) {
  if (typeof window === 'undefined') return;
  if (window.location.pathname !== path) {
    window.history.pushState(null, '', path);
  }
}

export function DashboardPilotPage() {
  const [routePath, setRoutePath] = React.useState<string>(() => readCurrentPath());
  const [authUser, setAuthUser] = React.useState<AuthUserDto | null>(null);
  const [authChecked, setAuthChecked] = React.useState<boolean>(false);
  const [workspaceUi, setWorkspaceUi] = React.useState<typeof import('@/pages/workspace') | null>(null);
  const [workspaceUiFailed, setWorkspaceUiFailed] = React.useState(false);
  const signedIn = authUser !== null;
  React.useEffect(() => {
    if (!signedIn) return;
    loadWorkspaceUi().then(setWorkspaceUi, () => setWorkspaceUiFailed(true));
  }, [signedIn]);
  const [snapshot, setSnapshot] = React.useState<LiveWorkspaceSnapshot | null>(null);
  const [refreshing, setRefreshing] = React.useState<boolean>(false);
  const [apiErrorBanner, setApiErrorBanner] = React.useState<string | null>(null);

  const [activeSection, setActiveSection] = React.useState<NavSectionId>('dashboard');
  const [salesSubTab, setSalesSubTab] = React.useState<SalesSubTab>('invoices');
  const [purchasesSubTab, setPurchasesSubTab] = React.useState<PurchasesSubTab>('invoices');
  const [onboardingDismissed, setOnboardingDismissed] = React.useState<boolean>(false);
  // Invoice builders mount on first use and then stay mounted (hidden), so a draft and its
  // idempotency key survive a visit to another tab or section. Posting discards the builder,
  // so the next invoice starts from freshly loaded data.
  const saleBuilderActive = activeSection === 'sales' && salesSubTab === 'new-sale';
  const purchaseBuilderActive = activeSection === 'purchases' && purchasesSubTab === 'new-purchase';
  const [saleBuilderOpened, setSaleBuilderOpened] = React.useState(false);
  const [purchaseBuilderOpened, setPurchaseBuilderOpened] = React.useState(false);
  if (saleBuilderActive && !saleBuilderOpened) setSaleBuilderOpened(true);
  if (purchaseBuilderActive && !purchaseBuilderOpened) setPurchaseBuilderOpened(true);

  const [uiState, setUiState] = React.useState<UiStateMode>('loading');
  const [isDark, setIsDark] = React.useState<boolean>(true);
  React.useEffect(() => {
    document.documentElement.classList.toggle('dark', isDark);
  }, [isDark]);
  const [chartCurr, setChartCurr] = React.useState<Currency>('IQD');
  const [activeTab, setActiveTab] = React.useState<LedgerFilterTab>('all');
  const [searchQuery, setSearchQuery] = React.useState<string>('');
  const [receiptOpen, setReceiptOpen] = React.useState<boolean>(false);
  const [toastMsg, setToastMsg] = React.useState<string | null>(null);

  const salesTriggerRef = React.useRef<HTMLButtonElement | null>(null);
  const receiptTriggerRef = React.useRef<HTMLButtonElement | null>(null);
  const toastTimerRef = React.useRef<number | null>(null);
  const pendingStocktake = React.useRef<{ key: string; sessionId: string } | null>(null);
  const pagesRef = React.useRef({ sales: 1, purchases: 1 });
  const reportFilterRef = React.useRef<{ period: SalesProfitPeriod; referenceDate?: string }>({ period: 'all' });
  const stocktakeDraftsRef = React.useRef<StocktakeDrafts>({});
  const hasSnapshotRef = React.useRef(false);
  const [workspaceGuard] = React.useState(createLatestGuard);
  const [reportGuard] = React.useState(createLatestGuard);

  React.useEffect(() => {
    const onPopState = () => setRoutePath(readCurrentPath());
    window.addEventListener('popstate', onPopState);
    return () => window.removeEventListener('popstate', onPopState);
  }, []);

  const goToRoute = React.useCallback((path: string) => {
    navigatePath(path);
    setRoutePath(path);
  }, []);

  const showToast = React.useCallback((message: string) => {
    setToastMsg(message);
    if (toastTimerRef.current !== null) {
      window.clearTimeout(toastTimerRef.current);
    }
    toastTimerRef.current = window.setTimeout(() => setToastMsg(null), 4000);
  }, []);

  // Everything that belongs to one signed-in session. In-flight responses are discarded too.
  const resetSession = React.useCallback(() => {
    workspaceGuard.invalidate();
    reportGuard.invalidate();
    pagesRef.current = { sales: 1, purchases: 1 };
    reportFilterRef.current = { period: 'all' };
    stocktakeDraftsRef.current = {};
    pendingStocktake.current = null;
    hasSnapshotRef.current = false;
    setSnapshot(null);
    setRefreshing(false);
    setApiErrorBanner(null);
  }, [workspaceGuard, reportGuard]);

  // Stable identity: pages and filters are read from refs so reloading never re-runs the session check.
  const loadWorkspace = React.useCallback(
    async (user: AuthUserDto) => {
      const isLatest = workspaceGuard.next();
      const isSameReportFilter = reportGuard.next();
      // The skeleton replaces the views, so it is only for the first load.
      if (hasSnapshotRef.current) setRefreshing(true);
      else setUiState('loading');
      setApiErrorBanner(null);
      try {
        const { sales, purchases } = pagesRef.current;
        const data = await fetchWorkspaceSnapshot(user, sales, purchases, undefined, reportFilterRef.current);
        if (!isLatest()) return;
        hasSnapshotRef.current = true;
        setSnapshot((prev) => (prev && !isSameReportFilter() ? { ...data, reports: prev.reports } : data));
        setRefreshing(false);
        setUiState('normal');
      } catch (err) {
        if (!isLatest()) return;
        setRefreshing(false);
        if (err instanceof ApiError && err.status === 401) {
          resetSession();
          setAuthUser(null);
          goToRoute('/login');
          return;
        }
        setApiErrorBanner(formatApiError(err));
        setUiState('error');
      }
    },
    [goToRoute, resetSession, workspaceGuard, reportGuard],
  );

  React.useEffect(() => {
    let cancelled = false;
    apiClient
      .getCurrentUser()
      .then((user) => {
        if (cancelled) return;
        setAuthUser(user);
        setAuthChecked(true);
        if (readCurrentPath() === '/login') {
          goToRoute('/app');
        }
        void loadWorkspace(user);
      })
      .catch(() => {
        if (cancelled) return;
        setAuthUser(null);
        setAuthChecked(true);
        setUiState('normal');
      });
    return () => {
      cancelled = true;
    };
  }, [loadWorkspace, goToRoute]);

  // Enforce role-based hub access client-side in addition to server-side [Authorize]
  React.useEffect(() => {
    if (!authUser) return;
    if (activeSection === 'purchases' && !canViewPurchasesHub(authUser.role)) {
      setActiveSection('dashboard');
    } else if (activeSection === 'sales' && !canViewSalesHub(authUser.role)) {
      setActiveSection('dashboard');
    }
  }, [authUser, activeSection]);

  const handleSignIn = async (email: string, password: string) => {
    try {
      const res = await apiClient.login(email, password);
      resetSession();
      setAuthUser(res.user);
      setActiveSection('dashboard');
      setSalesSubTab('invoices');
      goToRoute('/app');
      await loadWorkspace(res.user);
      showToast(`مرحباً ${res.user.fullName} — تم الاتصال الآمن بقاعدة البيانات.`);
      return { ok: true };
    } catch (err) {
      return { ok: false, error: formatApiError(err) };
    }
  };

  const handleLogout = async () => {
    try {
      await apiClient.logout();
    } catch {
      // Ignore logout network error and clear local session state
    }
    resetSession();
    setAuthUser(null);
    goToRoute('/login');
    showToast('تم تسجيل الخروج وإبطال الجلسة فوراً.');
  };

  const toggleTheme = React.useCallback(() => {
    setToastMsg(null);
    setIsDark((prev) => !prev);
  }, []);

  const handleOpenNewSale = React.useCallback(() => {
    setActiveSection('sales');
    setSalesSubTab('new-sale');
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }, []);

  const handleOpenNewPurchase = React.useCallback(() => {
    setActiveSection('purchases');
    setPurchasesSubTab('new-purchase');
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }, []);

  if (!authChecked) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-canvas text-ink">
        <p className="text-[14px] font-semibold text-muted">جارٍ التحقق من الجلسة الآمنة...</p>
      </main>
    );
  }

  if (!authUser) {
    if (routePath === '/' || routePath === '') {
      return (
        <>
          <Toast message={toastMsg} />
          <React.Suspense fallback={<div style={{ minHeight: '100vh', background: '#070B15' }} />}>
            <LandingPageView
              isDark={isDark}
              onToggleTheme={toggleTheme}
              onGoToLogin={() => goToRoute('/login')}
            />
          </React.Suspense>
        </>
      );
    }

    return (
      <main className="flex min-h-screen flex-col items-center justify-center bg-canvas py-8 text-ink">
        <Toast message={toastMsg} />
        <SignInView onSignIn={handleSignIn} onBackToLanding={() => goToRoute('/')} />
      </main>
    );
  }

  if (!workspaceUi) {
    return (
      <main className="flex min-h-screen flex-col items-center justify-center gap-3 bg-canvas text-ink">
        <p className="text-[14px] font-semibold text-muted">
          {workspaceUiFailed ? 'تعذر تحميل مساحة العمل. تحقق من الاتصال ثم أعد المحاولة.' : 'جارٍ تحميل مساحة العمل...'}
        </p>
        {workspaceUiFailed && <Button onClick={() => window.location.reload()}>إعادة المحاولة</Button>}
      </main>
    );
  }
  const {
    KpiCards,
    LedgerTable,
    QuickReceiptModal,
    WarehouseDistributionCard,
    WeeklySalesChart,
    AppShell,
    PurchaseInvoiceBuilder,
    SalesInvoiceBuilder,
    CustomersDebtView,
    InventoryStocktakingView,
    OperationalReportsView,
    PurchasesSuppliersView,
    SalesInvoicesView,
  } = workspaceUi;

  const products = snapshot?.products ?? [];
  const customers = snapshot?.customers ?? [];
  const suppliers = snapshot?.suppliers ?? [];
  const warehouses = snapshot?.warehouses ?? [];
  const salesInvoices = snapshot?.salesInvoices ?? [];
  const purchases = snapshot?.purchases ?? [];
  const ledgerEntries = snapshot?.ledgerEntries ?? [];
  const dashboard = snapshot?.dashboard ?? {
    totalSalesIqd: 0,
    totalSalesUsd: 0,
    totalReceivablesIqd: 0,
    totalReceivablesUsd: 0,
    totalPayablesIqd: 0,
    totalPayablesUsd: 0,
    lowStockCount: 0,
    productCount: 0,
    warehouseCount: 0,
    weeklySales: [],
  };

  const overLimitCount = customers.filter(
    (c) => c.iqdBal > c.iqdLimit || c.usdBal > c.usdLimit,
  ).length;

  const totalStockAll = warehouses.reduce(
    (sum, w) => sum + products.reduce((s, p) => s + (p.stockByWarehouse[w.id] ?? 0), 0),
    0,
  );
  const warehouseSummaries: WarehouseStockSummary[] = warehouses.map((w) => {
    const cartons = products.reduce((s, p) => s + (p.stockByWarehouse[w.id] ?? 0), 0);
    return {
      id: w.id,
      name: w.name,
      cartons,
      percent: totalStockAll > 0 ? Math.round((cartons / totalStockAll) * 100) : 0,
      tone: w.tone,
    };
  });

  const handleSubmitSale = async (params: {
    customerId: string;
    warehouseId: string;
    currency: Currency;
    lines: ReadonlyArray<{ productId: string; qty: number | string }>;
    paidRaw: string;
    overrideApproved: boolean;
    invoiceExchangeRate: number;
    idempotencyKey: string;
  }) => {
    try {
      const res = await apiCreateSale({
        customerId: params.customerId,
        warehouseId: params.warehouseId,
        currencyCode: params.currency,
        paidAmount: parseNormalizedNumber(params.paidRaw) || 0,
        creditOverrideRequested: params.overrideApproved,
        invoiceExchangeRate: params.invoiceExchangeRate,
        idempotencyKey: params.idempotencyKey,
        lines: params.lines.map((l) => ({
          productId: l.productId,
          quantity: parseNormalizedNumber(l.qty),
        })),
      });
      void loadWorkspace(authUser);
      showToast(
        `تم ترحيل الفاتورة ${res.invoiceNumber}${res.creditOverrideApproved ? ' (باعتماد تجاوز السقف)' : ''} وتحديث المخزون والذمة.`,
      );
      return true;
    } catch (err) {
      showToast(formatApiError(err));
      return false;
    }
  };

  const handleSubmitPurchase = async (params: {
    supplierId: string;
    warehouseId: string;
    currency: Currency;
    lines: ReadonlyArray<{ productId: string; qty: number | string; unitCost: number | string }>;
    paidRaw: string;
    invoiceExchangeRate: number;
    idempotencyKey: string;
  }) => {
    try {
      const res = await apiCreatePurchase({
        supplierId: params.supplierId,
        warehouseId: params.warehouseId,
        currencyCode: params.currency,
        invoiceExchangeRate: params.invoiceExchangeRate,
        paidAmount: parseNormalizedNumber(params.paidRaw) || 0,
        idempotencyKey: params.idempotencyKey,
        lines: params.lines.map((l) => ({
          productId: l.productId,
          quantity: parseNormalizedNumber(l.qty),
          unitCost: parseNormalizedNumber(l.unitCost),
        })),
      });
      void loadWorkspace(authUser);
      showToast(`تم ترحيل فاتورة الشراء ${res.invoiceNumber} وتحديث متوسط التكلفة والمخزون.`);
      return true;
    } catch (err) {
      showToast(formatApiError(err));
      return false;
    }
  };

  return (
    <>
      <Toast message={toastMsg} />

      <AppShell
        activeSection={activeSection}
        onSelectSection={setActiveSection}
        isDark={isDark}
        onToggleTheme={toggleTheme}
        onOpenReceipt={() => setReceiptOpen(true)}
        onOpenSales={handleOpenNewSale}
        activeWarehouseName={warehouses[0]?.name ?? 'المخزن الرئيسي'}
        userName={authUser.fullName}
        userRole={authUser.role}
        onLogout={() => void handleLogout()}
        receiptTriggerRef={receiptTriggerRef}
        salesTriggerRef={salesTriggerRef}
      >
        {(uiState === 'error' || apiErrorBanner) && (
          <div
            id="conflictBanner"
            role="alert"
            className="flex flex-wrap items-center justify-between gap-2.5 rounded-[var(--radius-panel)] border border-danger bg-danger-soft px-4 py-3 text-[13px] font-semibold text-danger"
          >
            <span>
              {apiErrorBanner ??
                'تعذّر حفظ التعديل: تم تحديث رصيد الصنف أو الفاتورة من مستخدم آخر. حدّث البيانات قبل إعادة المحاولة.'}
            </span>
            <Button size="sm" onClick={() => void loadWorkspace(authUser)}>
              تحديث البيانات الآن
            </Button>
          </div>
        )}

        {refreshing && (
          <p role="status" className="print-hide m-0 text-[12.5px] font-semibold text-muted">
            جارٍ تحديث البيانات...
          </p>
        )}

        {uiState === 'loading' && (
          <section
            id="loadingSkeleton"
            aria-busy="true"
            aria-label="جارٍ تحميل البيانات"
            className="flex flex-col gap-4"
          >
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
              {[0, 1, 2, 3].map((i) => (
                <div
                  key={i}
                  className="flex flex-col gap-2.5 rounded-[var(--radius-panel)] border border-border bg-surface p-4"
                >
                  <div className="h-4 w-3/5 animate-pulse rounded bg-border" />
                  <div className="h-7 w-3/4 animate-pulse rounded bg-border" />
                  <div className="h-4 w-2/3 animate-pulse rounded bg-border" />
                </div>
              ))}
            </div>
          </section>
        )}

        {uiState === 'empty' && (
          <section
            id="emptyState"
            aria-label="لا توجد بيانات"
            className="flex flex-col items-center gap-2.5 rounded-[var(--radius-panel)] border border-dashed border-border-strong bg-surface px-5 py-10 text-center"
          >
            <FileText className="h-10 w-10 text-muted" aria-hidden="true" />
            <h2 className="m-0 text-[17px] font-bold text-ink">
              لا توجد فواتير أو حركات مطابقة حالياً
            </h2>
            <div className="mt-2 flex flex-wrap justify-center gap-2">
              {canCreateSalesOrReceipts(authUser.role) && (
                <Button variant="primary" onClick={handleOpenNewSale}>+ إنشاء فاتورة بيع</Button>
              )}
              <Button onClick={() => setUiState('normal')}>العودة للبيانات</Button>
            </div>
          </section>
        )}

        {(uiState === 'normal' || uiState === 'error') && snapshot && (
          <>
            {activeSection === 'dashboard' && (
              <section id="view-dashboard" aria-label="الرئيسية" className="flex flex-col gap-5">
                <div className="flex flex-wrap items-end justify-between gap-3">
                  <div>
                    <h1 className="m-0 text-[22px] font-extrabold tracking-[-0.015em] text-ink">
                      لوحة الأعمال اليومية — تريدكور
                    </h1>
                    <p className="m-0 mt-0.5 text-[13px] text-muted">
                      أرصدة الدينار العراقي (د.ع) والدولار الأمريكي ($) مفصولة بالكامل حسب المخازن
                    </p>
                  </div>
                  <div
                    className="inline-flex overflow-hidden rounded-[var(--radius-control)] border border-border-strong"
                    role="group"
                    aria-label="اختيار عملة الرسم البياني"
                  >
                    <button
                      type="button"
                      aria-pressed={chartCurr === 'IQD'}
                      onClick={() => setChartCurr('IQD')}
                      className={cn(
                        'cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors',
                        chartCurr === 'IQD'
                          ? 'bg-primary-fill text-primary-ink'
                          : 'bg-surface text-muted hover:text-ink',
                      )}
                    >
                      دينار عراقي (د.ع)
                    </button>
                    <button
                      type="button"
                      aria-pressed={chartCurr === 'USD'}
                      onClick={() => setChartCurr('USD')}
                      className={cn(
                        'cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors',
                        chartCurr === 'USD'
                          ? 'bg-primary-fill text-primary-ink'
                          : 'bg-surface text-muted hover:text-ink',
                      )}
                    >
                      دولار أمريكي ($)
                    </button>
                  </div>
                </div>

                {!onboardingDismissed && (
                  <div
                    id="onboardingChecklist"
                    className="print-hide flex flex-wrap items-center justify-between gap-3 rounded-[var(--radius-panel)] border border-primary/25 bg-primary-soft/50 px-4 py-3"
                  >
                    <div className="flex flex-wrap items-center gap-4 text-[12.5px]">
                      <span className="font-extrabold text-primary">بداية العمل السريعة:</span>
                      <button
                        type="button"
                        onClick={() => setActiveSection('inventory')}
                        className="inline-flex cursor-pointer items-center gap-1.5 font-semibold text-ink hover:text-primary"
                      >
                        <CheckCircle2 className="h-3.5 w-3.5 text-primary" aria-hidden="true" />
                        <span>1. مراجعة الأصناف والمخازن</span>
                      </button>
                      {canCreateSalesOrReceipts(authUser.role) && (
                        <button
                          type="button"
                          onClick={handleOpenNewSale}
                          className="inline-flex cursor-pointer items-center gap-1.5 font-semibold text-ink hover:text-primary"
                        >
                          <CheckCircle2 className="h-3.5 w-3.5 text-primary" aria-hidden="true" />
                          <span>2. إصدار فاتورة بيع بالجملة</span>
                        </button>
                      )}
                      <button
                        type="button"
                        onClick={() => setActiveSection('reports')}
                        className="inline-flex cursor-pointer items-center gap-1.5 font-semibold text-ink hover:text-primary"
                      >
                        <CheckCircle2 className="h-3.5 w-3.5 text-primary" aria-hidden="true" />
                        <span>3. متابعة الذمم وصافي الربح</span>
                      </button>
                    </div>
                    <button
                      type="button"
                      aria-label="إخفاء قائمة البداية السريعة"
                      onClick={() => setOnboardingDismissed(true)}
                      className="cursor-pointer rounded p-1 text-muted hover:text-ink"
                    >
                      <X className="h-4 w-4" aria-hidden="true" />
                    </button>
                  </div>
                )}

                <KpiCards dashboard={dashboard} overLimitCount={overLimitCount} />

                <div className="grid grid-cols-1 gap-4 lg:grid-cols-[1.4fr_1fr]">
                  <WeeklySalesChart currency={chartCurr} weeklySales={dashboard.weeklySales} />
                  <WarehouseDistributionCard warehouses={warehouseSummaries} />
                </div>

                <LedgerTable
                  entries={ledgerEntries}
                  activeTab={activeTab}
                  onTabChange={setActiveTab}
                  searchQuery={searchQuery}
                  onSearchChange={setSearchQuery}
                />
              </section>
            )}

            {activeSection === 'sales' && canViewSalesHub(authUser.role) && (
              <div className="flex flex-col gap-5">
                <div
                  role="tablist"
                  aria-label="أقسام المبيعات والعملاء"
                  className="print-hide flex flex-wrap gap-2 border-b border-border pb-3"
                >
                  {(
                    [
                      { id: 'new-sale', label: '+ فاتورة بيع جديدة' },
                      { id: 'invoices', label: 'سجل فواتير البيع' },
                      { id: 'customers', label: 'ذمم العملاء والتحصيل' },
                    ] as const
                  ).filter((tab) => getSalesTabIds(authUser.role).includes(tab.id)).map((tab) => (
                    <button
                      key={tab.id}
                      type="button"
                      role="tab"
                      data-sales-tab={tab.id}
                      aria-selected={salesSubTab === tab.id}
                      onClick={() => setSalesSubTab(tab.id)}
                      className={cn(
                        'cursor-pointer rounded-[var(--radius-control)] px-3.5 py-2 text-[13px] font-bold transition-colors',
                        salesSubTab === tab.id
                          ? 'bg-primary-fill text-primary-ink'
                          : 'border border-border bg-surface text-ink-2 hover:bg-surface-sub',
                      )}
                    >
                      {tab.label}
                    </button>
                  ))}
                </div>

                {salesSubTab === 'invoices' && (
                  <SalesInvoicesView
                    invoices={salesInvoices}
                    pagination={snapshot.salesPagination}
                    userRole={authUser.role}
                    onPageChange={(nextPage) => {
                      pagesRef.current.sales = nextPage;
                      void loadWorkspace(authUser);
                    }}
                    onOpenNewSale={() => setSalesSubTab('new-sale')}
                    onLoadPrintLines={async (invoiceId) => {
                      const detail = await fetchSalesInvoicePrint(invoiceId);
                      return detail.lines.map((l) => ({
                        productId: l.productId,
                        name: l.productName,
                        qty: l.quantity,
                        qtyLabel: String(l.quantity),
                        unitPrice: l.unitPrice,
                        subtotal: l.lineTotal,
                      }));
                    }}
                    onReturnInvoice={async (invoiceId, idempotencyKey) => {
                      try {
                        await apiReturnSale(invoiceId, idempotencyKey);
                        void loadWorkspace(authUser);
                        showToast('تم تسجيل مرتجع البيع وإرجاع الكميات للمخزن في قاعدة البيانات.');
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                  />
                )}

                {salesSubTab === 'customers' && authUser.role !== 'WarehouseManager' && (
                  <CustomersDebtView
                    customers={customers}
                    userRole={authUser.role}
                    onOpenReceipt={() => setReceiptOpen(true)}
                    onLoadStatement={fetchCustomerStatement}
                    onAddCustomer={async (params) => {
                      try {
                        const created = await apiCreateCustomer({
                          name: params.name,
                          city: params.city || 'بغداد',
                          iqdCreditLimit: parseNormalizedNumber(params.iqdLimitRaw) || 0,
                          usdCreditLimit: parseNormalizedNumber(params.usdLimitRaw) || 0,
                        }, params.idempotencyKey);
                        void loadWorkspace(authUser);
                        showToast(`تمت إضافة العميل «${created.name}» بنجاح.`);
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onUpdateCustomer={async (params) => {
                      try {
                        const updated = await apiUpdateCustomer(params.id, {
                          name: params.name,
                          city: params.city || 'بغداد',
                          iqdCreditLimit: parseNormalizedNumber(params.iqdLimitRaw) || 0,
                          usdCreditLimit: parseNormalizedNumber(params.usdLimitRaw) || 0,
                        });
                        void loadWorkspace(authUser);
                        showToast(`تم تحديث بيانات العميل «${updated.name}» بنجاح.`);
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onArchiveCustomer={async (customerId) => {
                      try {
                        await apiArchiveCustomer(customerId);
                        void loadWorkspace(authUser);
                        showToast('تمت أرشفة العميل مع الاحتفاظ بسجلاته التاريخية.');
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                  />
                )}
              </div>
            )}

            {saleBuilderOpened && canCreateSalesOrReceipts(authUser.role) && (
              <div hidden={!saleBuilderActive}>
                <SalesInvoiceBuilder
                  catalog={products}
                  customers={customers}
                  warehouses={warehouses}
                  userRole={authUser.role}
                  onSubmitSale={handleSubmitSale}
                  onSuccessNavigate={() => {
                    setSaleBuilderOpened(false);
                    setSalesSubTab('invoices');
                  }}
                />
              </div>
            )}

            {activeSection === 'purchases' && canViewPurchasesHub(authUser.role) && (
              <div className="flex flex-col gap-5">
                <div
                  role="tablist"
                  aria-label="أقسام المشتريات والموردين"
                  className="print-hide flex flex-wrap gap-2 border-b border-border pb-3"
                >
                  {(
                    [
                      { id: 'new-purchase', label: '+ فاتورة شراء جديدة' },
                      { id: 'invoices', label: 'فواتير الشراء والموردون' },
                    ] as const
                  ).map((tab) => (
                    <button
                      key={tab.id}
                      type="button"
                      role="tab"
                      data-purchases-tab={tab.id}
                      aria-selected={purchasesSubTab === tab.id}
                      onClick={() => setPurchasesSubTab(tab.id)}
                      className={cn(
                        'cursor-pointer rounded-[var(--radius-control)] px-3.5 py-2 text-[13px] font-bold transition-colors',
                        purchasesSubTab === tab.id
                          ? 'bg-primary-fill text-primary-ink'
                          : 'border border-border bg-surface text-ink-2 hover:bg-surface-sub',
                      )}
                    >
                      {tab.label}
                    </button>
                  ))}
                </div>

                {purchasesSubTab === 'invoices' && (
                  <PurchasesSuppliersView
                    purchases={purchases}
                    suppliers={suppliers}
                    products={products}
                    pagination={snapshot.purchasesPagination}
                    userRole={authUser.role}
                    onPageChange={(nextPage) => {
                      pagesRef.current.purchases = nextPage;
                      void loadWorkspace(authUser);
                    }}
                    onOpenNewPurchase={handleOpenNewPurchase}
                    onPurchaseAction={async (purchaseId, action, idempotencyKey, confirmedCreditNoteAmount, returnedLines) => {
                      try {
                        await apiPurchaseAction(purchaseId, action, idempotencyKey, confirmedCreditNoteAmount, returnedLines);
                        void loadWorkspace(authUser);
                        showToast(
                          action === 'void'
                            ? 'تم إلغاء فاتورة الشراء وعكس الكميات ومتوسط التكلفة.'
                            : returnedLines?.length
                              ? 'تم إصدار الإشعار الدائن وخصم الكميات المرتجعة من المخزن.'
                              : 'تم إصدار الإشعار الدائن دون خصم أي كمية من المخزن.',
                        );
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onSubmitSupplierPayment={async (params) => {
                      try {
                        await apiRecordSupplierPayment({
                          supplierId: params.supplierId,
                          currencyCode: params.currency,
                          amount: parseNormalizedNumber(params.amountRaw),
                          idempotencyKey: params.idempotencyKey,
                        });
                        void loadWorkspace(authUser);
                        showToast('تم ترحيل سند الصرف للمورد بنجاح.');
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onAddSupplier={async (params) => {
                      try {
                        const created = await apiCreateSupplier(params, params.idempotencyKey);
                        void loadWorkspace(authUser);
                        showToast(`تمت إضافة المورد «${created.name}» بنجاح.`);
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onUpdateSupplier={async (params) => {
                      try {
                        const updated = await apiUpdateSupplier(params.id, {
                          name: params.name,
                          contact: params.contact,
                        });
                        void loadWorkspace(authUser);
                        showToast(`تم تحديث بيانات المورد «${updated.name}» بنجاح.`);
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                    onArchiveSupplier={async (supplierId) => {
                      try {
                        await apiArchiveSupplier(supplierId);
                        void loadWorkspace(authUser);
                        showToast('تمت أرشفة المورد مع الاحتفاظ بسجلاته التاريخية.');
                        return true;
                      } catch (err) {
                        showToast(formatApiError(err));
                        return false;
                      }
                    }}
                  />
                )}
              </div>
            )}

            {purchaseBuilderOpened && canViewPurchasesHub(authUser.role) && (
              <div hidden={!purchaseBuilderActive}>
                <PurchaseInvoiceBuilder
                  catalog={products}
                  suppliers={suppliers}
                  warehouses={warehouses}
                  onSubmitPurchase={handleSubmitPurchase}
                  onSuccessNavigate={() => {
                    setPurchaseBuilderOpened(false);
                    setPurchasesSubTab('invoices');
                  }}
                />
              </div>
            )}

            {activeSection === 'inventory' && (
              <InventoryStocktakingView
                products={products}
                warehouses={warehouses}
                userRole={authUser.role}
                drafts={stocktakeDraftsRef.current}
                onAddProduct={async (params) => {
                  try {
                    await apiCreateProduct({
                      name: params.name,
                      sku: params.sku,
                      barcode: params.barcode,
                      uom: params.uom,
                      iqdPrice: parseNormalizedNumber(params.priceRaw) || 0,
                      usdPrice: parseNormalizedNumber(params.usdPriceRaw) || 0,
                    }, params.idempotencyKey);
                    void loadWorkspace(authUser);
                    showToast(`تمت إضافة الصنف «${params.name}» بنجاح.`);
                    return true;
                  } catch (err) {
                    showToast(formatApiError(err));
                    return false;
                  }
                }}
                onUpdateProduct={async (params) => {
                  try {
                    await apiUpdateProduct(params.id, {
                      name: params.name,
                      sku: params.sku,
                      barcode: params.barcode,
                      uom: params.uom,
                      iqdPrice: parseNormalizedNumber(params.priceRaw) || 0,
                      usdPrice: parseNormalizedNumber(params.usdPriceRaw) || 0,
                      reorderLevel: params.reorderLevel,
                      rowVersion: params.rowVersion,
                    });
                    void loadWorkspace(authUser);
                    showToast(`تم تحديث الصنف «${params.name}» بنجاح.`);
                    return true;
                  } catch (err) {
                    showToast(formatApiError(err));
                    return false;
                  }
                }}
                onArchiveProduct={async (productId) => {
                  try {
                    await apiArchiveProduct(productId);
                    void loadWorkspace(authUser);
                    showToast('تمت أرشفة الصنف مع الاحتفاظ بتاريخ الحركات والفواتير.');
                    return true;
                  } catch (err) {
                    showToast(formatApiError(err));
                    return false;
                  }
                }}
                onTransfer={async (params) => {
                  try {
                    const qty = parseNormalizedNumber(params.qtyRaw);
                    await apiTransferStock({
                      productId: params.productId,
                      fromWarehouseId: params.fromWh,
                      toWarehouseId: params.toWh,
                      quantity: qty,
                      idempotencyKey: params.idempotencyKey,
                    });
                    void loadWorkspace(authUser);
                    showToast(`تم تحويل ${qty} وحدة بين المخازن بنجاح.`);
                    return true;
                  } catch (err) {
                    showToast(formatApiError(err));
                    return false;
                  }
                }}
                onApproveStocktake={async (warehouseId, counts, bookVersions, idempotencyKey) => {
                  try {
                    const items = Object.entries(counts)
                      .filter(([pid]) => products.some((p) => p.id === pid))
                      .map(([productId, raw]) => ({
                        productId,
                        countedQuantity: parseNormalizedNumber(raw) || 0,
                        bookRowVersion: bookVersions[productId] ?? '',
                      }));
                    if (pendingStocktake.current?.key !== idempotencyKey) {
                      const session = await apiSubmitStocktake({ warehouseId, items });
                      pendingStocktake.current = { key: idempotencyKey, sessionId: session.id };
                    }
                    await apiApproveStocktake(pendingStocktake.current.sessionId, idempotencyKey);
                    pendingStocktake.current = null;
                    void loadWorkspace(authUser);
                    showToast('تم اعتماد فروقات الجرد وتحديث الأرصدة الدفترية بنجاح.');
                    return true;
                  } catch (err) {
                    if (err instanceof ApiError && err.status === 409) {
                      pendingStocktake.current = null;
                      void loadWorkspace(authUser);
                    }
                    showToast(formatApiError(err));
                    return false;
                  }
                }}
              />
            )}

            {activeSection === 'reports' && (
              <OperationalReportsView
                reports={snapshot.reports}
                onExportToast={showToast}
                onSalesPeriodChange={async (period, referenceDate) => {
                  reportFilterRef.current = { period, referenceDate };
                  const isLatest = reportGuard.next();
                  try {
                    const updated = await fetchOperationalReports(period, referenceDate);
                    if (!isLatest()) return;
                    setSnapshot((prev) => (prev ? { ...prev, reports: updated } : prev));
                  } catch (err) {
                    if (isLatest()) showToast(formatApiError(err));
                  }
                }}
              />
            )}
          </>
        )}
      </AppShell>

      <QuickReceiptModal
        open={receiptOpen}
        onOpenChange={setReceiptOpen}
        triggerRef={receiptTriggerRef}
        customers={customers}
        onSubmitReceipt={async (params) => {
          try {
            const amt = parseNormalizedNumber(params.amountRaw);
            await apiRecordReceipt({
              customerId: params.customerId,
              currencyCode: params.currency,
              amount: amt,
              idempotencyKey: params.idempotencyKey,
            });
            void loadWorkspace(authUser);
            showToast(
              `تم ترحيل سند القبض بمبلغ ${formatMoney(amt, params.currency)} وتحديث رصيد العميل.`,
            );
            return true;
          } catch (err) {
            showToast(formatApiError(err));
            return false;
          }
        }}
      />
    </>
  );
}
