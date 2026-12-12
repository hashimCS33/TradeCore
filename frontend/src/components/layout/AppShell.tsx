import * as React from 'react';
import {
  BarChart3,
  FileText,
  LayoutDashboard,
  LogOut,
  Menu,
  Moon,
  Package,
  ShoppingBag,
  Sun,
  X,
} from 'lucide-react';
import { Button } from '@/components/ui/button';
import { canCreateSalesOrReceipts, getArabicRoleLabel, getVisibleHubs } from '@/lib/rbac';
import { cn } from '@/lib/utils';
import type { NavSectionId } from '@/types/trade';

interface NavItem {
  id: NavSectionId;
  label: string;
  shortLabel: string;
  shortcut: string;
  icon: React.ComponentType<{ className?: string }>;
}

const HUB_ITEMS: ReadonlyArray<NavItem> = [
  { id: 'dashboard', label: 'الرئيسية', shortLabel: 'الرئيسية', shortcut: 'F1', icon: LayoutDashboard },
  { id: 'sales', label: 'المبيعات والعملاء', shortLabel: 'المبيعات', shortcut: 'F2', icon: FileText },
  { id: 'purchases', label: 'المشتريات والموردون', shortLabel: 'المشتريات', shortcut: 'F3', icon: ShoppingBag },
  { id: 'inventory', label: 'المخازن والأصناف', shortLabel: 'المخازن', shortcut: 'F4', icon: Package },
  { id: 'reports', label: 'التقارير', shortLabel: 'التقارير', shortcut: 'F5', icon: BarChart3 },
];

export interface AppShellProps {
  activeSection: NavSectionId;
  onSelectSection: (section: NavSectionId) => void;
  isDark: boolean;
  onToggleTheme: () => void;
  onOpenReceipt: () => void;
  onOpenSales: () => void;
  companyName?: string;
  activeWarehouseName?: string;
  userName?: string;
  userRole?: string;
  onLogout?: () => void;
  receiptTriggerRef: React.RefObject<HTMLButtonElement | null>;
  salesTriggerRef: React.RefObject<HTMLButtonElement | null>;
  children: React.ReactNode;
}

export function AppShell({
  activeSection,
  onSelectSection,
  isDark,
  onToggleTheme,
  onOpenReceipt,
  onOpenSales,
  companyName = 'مجموعة الرافدين لتجارة الجملة',
  activeWarehouseName = 'المخزن الرئيسي',
  userName,
  userRole,
  onLogout,
  receiptTriggerRef,
  salesTriggerRef,
  children,
}: AppShellProps) {
  const [mobileMenuOpen, setMobileMenuOpen] = React.useState(false);
  const openMenuBtnRef = React.useRef<HTMLButtonElement | null>(null);
  const closeMenuBtnRef = React.useRef<HTMLButtonElement | null>(null);

  const visibleHubIds = React.useMemo(() => new Set(getVisibleHubs(userRole)), [userRole]);
  const visibleHubs = React.useMemo(
    () => HUB_ITEMS.filter((item) => visibleHubIds.has(item.id)),
    [visibleHubIds],
  );
  const canSellOrCollect = canCreateSalesOrReceipts(userRole);

  React.useEffect(() => {
    if (mobileMenuOpen) {
      closeMenuBtnRef.current?.focus();
    }
  }, [mobileMenuOpen]);

  React.useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && mobileMenuOpen) {
        setMobileMenuOpen(false);
        requestAnimationFrame(() => openMenuBtnRef.current?.focus());
        return;
      }
      const match = visibleHubs.find((item) => item.shortcut === e.key);
      if (match) {
        const tag = (document.activeElement as HTMLElement | null)?.tagName ?? '';
        const hasDialog = Boolean(document.querySelector('[role="dialog"]'));
        if (!hasDialog && tag !== 'INPUT' && tag !== 'SELECT' && tag !== 'TEXTAREA') {
          e.preventDefault();
          onSelectSection(match.id);
        }
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [mobileMenuOpen, visibleHubs, onSelectSection]);

  // A short fade between sections. The views stay mounted, so typed input is never lost.
  const mainRef = React.useRef<HTMLElement | null>(null);
  const firstSection = React.useRef(true);
  React.useEffect(() => {
    void import('gsap');
  }, []);
  React.useEffect(() => {
    if (firstSection.current) {
      firstSection.current = false;
      return;
    }
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    let cancelled = false;
    void import('gsap').then(({ gsap }) => {
      if (cancelled || !mainRef.current) return;
      gsap.fromTo(mainRef.current.children, { opacity: 0, y: 14 }, { opacity: 1, y: 0, duration: 0.45, ease: 'power3.out', stagger: 0.04, overwrite: true, clearProps: 'all' });
    });
    return () => {
      cancelled = true;
    };
  }, [activeSection]);

  const activeTitle = visibleHubs.find((i) => i.id === activeSection)?.label ?? 'الرئيسية';

  const handleNavClick = (id: NavSectionId) => {
    onSelectSection(id);
    setMobileMenuOpen(false);
  };

  return (
    <>
      <a href="#main-content" className="skip-link">
        تخطي إلى المحتوى الرئيسي
      </a>

      {/* Cedar Navy Horizontal Top Navigation Bar (Refined Direction C — Nahrain Modern) */}
      <header
        id="appTopbar"
        className="print-hide sticky top-0 z-30 border-b border-[var(--rail-border)] bg-rail/90 text-rail-ink backdrop-blur-md"
      >
        <div className="mx-auto flex max-w-[1440px] items-center justify-between gap-3 px-3 py-2.5 sm:px-5">
          {/* Brand + Active Warehouse */}
          <div className="flex min-w-0 items-center gap-3">
            <button
              ref={openMenuBtnRef}
              id="openSidebarBtn"
              type="button"
              aria-expanded={mobileMenuOpen}
              aria-controls="mobileMenuPanel"
              onClick={() => setMobileMenuOpen((v) => !v)}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-[var(--radius-control)] border border-[var(--rail-border)] bg-rail-surface px-2.5 py-1.5 text-[12.5px] font-semibold text-rail-ink lg:hidden"
            >
              <Menu className="h-4 w-4" aria-hidden="true" />
              <span>القائمة</span>
            </button>

            <div className="flex min-w-0 items-center gap-2.5">
              <div
                aria-hidden="true"
                className="grid h-[34px] w-[34px] shrink-0 place-items-center rounded-[var(--radius-control)] border-[1.5px] border-primary-fill text-[13px] font-extrabold text-primary-ink shadow-[0_6px_22px_-6px_var(--color-primary-fill)]"
                style={{ fontFamily: 'var(--font-heading)' }}
              >
                TC
              </div>
              <div className="min-w-0 max-[479px]:sr-only">
                <div
                  className="truncate text-[15.5px] leading-tight font-extrabold text-primary-ink"
                  style={{ fontFamily: 'var(--font-heading)' }}
                >
                  تريدكور · TradeCore
                </div>
                <div className="hidden truncate text-[11px] text-rail-muted sm:block">
                  {companyName}
                </div>
              </div>
            </div>

            <span
              aria-label="المخزن النشط"
              className="hidden items-center gap-1.5 rounded-full border border-[var(--rail-border)] bg-rail-surface px-2.5 py-1 text-[11px] font-semibold whitespace-nowrap text-rail-ink xl:inline-flex"
            >
              <span className="inline-block h-[7px] w-[7px] rounded-full bg-ok" aria-hidden="true" />
              {activeWarehouseName}
            </span>
          </div>

          {/* Desktop 5 Role-Based Hubs */}
          <nav aria-label="الأقسام الرئيسية" className="hidden items-center gap-1 lg:flex">
            {visibleHubs.map((item) => {
              const Icon = item.icon;
              const isCurrent = activeSection === item.id;
              return (
                <button
                  key={item.id}
                  type="button"
                  data-view={item.id}
                  aria-label={item.label}
                  aria-current={isCurrent ? 'page' : undefined}
                  onClick={() => handleNavClick(item.id)}
                  className={cn(
                    'app-nav-item relative inline-flex min-h-[40px] cursor-pointer items-center gap-1.5 rounded-[var(--radius-control)] px-3 text-[13px] whitespace-nowrap transition-colors',
                    isCurrent
                      ? 'bg-rail-surface font-bold text-primary-ink'
                      : 'font-medium text-rail-ink/85 hover:bg-rail-surface hover:text-primary-ink',
                  )}
                >
                  <Icon className="h-4 w-4 shrink-0" aria-hidden="true" />
                  <span className="hidden 2xl:inline">{item.label}</span>
                  <span className="2xl:hidden">{item.shortLabel}</span>
                </button>
              );
            })}
          </nav>

          {/* Actions, User Role Badge & Theme */}
          <div className="flex shrink-0 items-center gap-2">
            {canSellOrCollect && (
              <>
                <Button
                  ref={receiptTriggerRef}
                  id="openReceiptBtn"
                  onClick={onOpenReceipt}
                  className="hidden border-[var(--rail-border)] bg-rail-surface text-rail-ink hover:bg-rail-kbd-bg sm:inline-flex"
                >
                  + سند قبض
                </Button>
                <Button
                  ref={salesTriggerRef}
                  id="openSalesBtn"
                  variant="primary"
                  onClick={onOpenSales}
                >
                  + فاتورة بيع
                </Button>
              </>
            )}

            <button
              id="themeToggle"
              type="button"
              aria-pressed={isDark}
              onClick={onToggleTheme}
              title={isDark ? 'الوضع الفاتح' : 'الوضع الداكن'}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-[var(--radius-control)] border border-[var(--rail-border)] bg-rail-surface px-2.5 py-1.5 text-[12px] font-semibold text-rail-ink hover:bg-rail-kbd-bg"
            >
              {isDark ? (
                <Sun className="h-3.5 w-3.5" aria-hidden="true" />
              ) : (
                <Moon className="h-3.5 w-3.5" aria-hidden="true" />
              )}
              <span id="themeLabel" className="hidden xl:inline">
                {isDark ? 'فاتح' : 'داكن'}
              </span>
            </button>

            <div className="hidden items-center gap-2 rounded-[var(--radius-control)] border border-[var(--rail-border)] bg-rail-surface px-2.5 py-1 text-[11.5px] md:flex">
              <span className="hidden max-w-[120px] truncate font-semibold text-rail-ink xl:inline">
                {userName ?? 'مستخدم'}
              </span>
              <span className="rounded bg-primary/25 px-1.5 py-0.5 text-[10.5px] font-bold text-rail-ink">
                {getArabicRoleLabel(userRole)}
              </span>
            </div>

            {onLogout && (
              <button
                id="logoutBtn"
                type="button"
                onClick={onLogout}
                title="تسجيل الخروج"
                className="inline-flex cursor-pointer items-center gap-1 rounded-[var(--radius-control)] border border-[var(--rail-border)] bg-rail-surface px-2.5 py-1.5 text-[12px] font-semibold text-rail-ink hover:bg-danger-fill hover:text-primary-ink"
              >
                <LogOut className="h-3.5 w-3.5" aria-hidden="true" />
                <span className="hidden md:inline">خروج</span>
              </button>
            )}
          </div>
        </div>

        {/* Mobile / Tablet Expandable Menu (< 1024px) */}
        {mobileMenuOpen && (
          <div
            id="mobileMenuPanel"
            className="border-t border-[var(--rail-border)] bg-rail px-3 py-3 lg:hidden"
          >
            <div className="mb-2 flex items-center justify-between text-[12px] text-rail-muted">
              <span>
                {userName} · {getArabicRoleLabel(userRole)}
              </span>
              <button
                ref={closeMenuBtnRef}
                id="closeSidebarBtn"
                type="button"
                aria-label="إغلاق القائمة"
                onClick={() => {
                  setMobileMenuOpen(false);
                  requestAnimationFrame(() => openMenuBtnRef.current?.focus());
                }}
                className="cursor-pointer rounded-[var(--radius-control)] border border-[var(--rail-border)] p-1 text-rail-ink"
              >
                <X className="h-4 w-4" aria-hidden="true" />
              </button>
            </div>
            <nav aria-label="قائمة الجوال" className="grid grid-cols-1 gap-1.5 sm:grid-cols-2">
              {visibleHubs.map((item) => {
                const Icon = item.icon;
                const isCurrent = activeSection === item.id;
                return (
                  <button
                    key={item.id}
                    type="button"
                    data-view-mobile={item.id}
                    aria-current={isCurrent ? 'page' : undefined}
                    onClick={() => handleNavClick(item.id)}
                    className={cn(
                      'flex cursor-pointer items-center gap-2 rounded-[var(--radius-control)] px-3 py-2 text-right text-[13px]',
                      isCurrent
                        ? 'bg-primary-fill font-bold text-primary-ink'
                        : 'bg-rail-surface font-medium text-rail-ink',
                    )}
                  >
                    <Icon className="h-4 w-4 shrink-0" aria-hidden="true" />
                    <span>{item.label}</span>
                  </button>
                );
              })}
            </nav>
          </div>
        )}
      </header>

      {/* Main Workspace */}
      <main
        id="main-content"
        ref={mainRef}
        tabIndex={-1}
        className="mx-auto flex w-full max-w-[1440px] min-w-0 flex-col gap-5 px-3 pt-4 pb-20 sm:px-6 sm:pt-6 sm:pb-10"
      >
        <div className="print-hide flex items-center justify-between text-[12.5px] text-muted sm:hidden">
          <span>
            {companyName} / <strong id="crumbTitle" className="text-ink">{activeTitle}</strong>
          </span>
          <span>{activeWarehouseName}</span>
        </div>
        {children}
      </main>

      {/* Mobile Bottom Quick Navigation (< 640px, role-filtered) */}
      <nav
        aria-label="التنقل السريع للجوال"
        className="print-hide fixed right-0 bottom-0 left-0 z-30 flex items-center justify-around border-t border-border bg-surface px-1 py-1.5 sm:hidden"
      >
        {visibleHubs.slice(0, 4).map((m) => (
          <button
            key={m.id}
            type="button"
            aria-current={activeSection === m.id ? 'page' : undefined}
            onClick={() => handleNavClick(m.id)}
            className={cn(
              'flex min-h-[44px] flex-1 cursor-pointer flex-col items-center justify-center text-[11px] font-semibold',
              activeSection === m.id ? 'font-bold text-primary' : 'text-muted',
            )}
          >
            <span>{m.shortLabel}</span>
          </button>
        ))}
        {canSellOrCollect && (
          <button
            type="button"
            onClick={onOpenSales}
            className="flex min-h-[44px] flex-1 cursor-pointer flex-col items-center justify-center text-[11px] font-bold text-primary"
          >
            <span>+ بيع</span>
          </button>
        )}
      </nav>
    </>
  );
}
