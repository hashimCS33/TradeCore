import * as React from 'react';
import {
  ArrowLeft,
  Check,
  CheckCircle2,
  FileText,
  MessageCircle,
  Moon,
  Sparkle,
  Sun,
  Users,
  Warehouse,
} from 'lucide-react';
import { Button } from '@/components/ui/button';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { HeroDashboard } from '@/components/landing/HeroDashboard';
import { useHomeMotion } from '@/components/landing/useHomeMotion';
import '@/components/landing/home.css';
import { normalizeNumericInput, parseNormalizedNumber } from '@/lib/digits';
import { getWhatsAppConfig } from '@/lib/publicConfig';
import { apiSubmitDemoRequest } from '@/lib/tradeApi';

export interface LandingPageViewProps {
  isDark: boolean;
  onToggleTheme: () => void;
  onGoToLogin: () => void;
}

const FEATURES = [
  {
    icon: Warehouse,
    title: 'المخزون',
    desc: 'المخازن المتعددة والجرد الفعلي',
    points: ['تحويل بين المخازن', 'جرد فعلي واعتماد الفروقات', 'منع البيع برصيد سالب'],
  },
  {
    icon: FileText,
    title: 'الفواتير',
    desc: 'فواتير البيع والشراء بالدينار والدولار',
    points: ['فواتير جملة ومشتريات', 'طباعة A4 نظيفة', 'تصدير CSV للتدقيق'],
  },
  {
    icon: Users,
    title: 'الديون',
    desc: 'ذمم العملاء والموردين',
    points: ['كشف حساب فوري', 'أعمار الذمم', 'سقف ائتمان وسندات قبض'],
  },
];

const CHECKS = ['دينار ودولار', 'جرد المخزون', 'مخازن متعددة'];

export function LandingPageView({
  isDark,
  onToggleTheme,
  onGoToLogin,
}: LandingPageViewProps) {
  const [demoOpen, setDemoOpen] = React.useState(false);
  const light = !isDark;
  const [activeLink, setActiveLink] = React.useState('preview');
  const rootRef = React.useRef<HTMLDivElement>(null);
  useHomeMotion(rootRef);

  React.useEffect(() => {
    const features = document.getElementById('features');
    if (!features) return;
    const observer = new IntersectionObserver(
      ([entry]) => setActiveLink(entry!.isIntersecting ? 'features' : 'preview'),
      { rootMargin: '-45% 0px -45% 0px' },
    );
    observer.observe(features);
    return () => observer.disconnect();
  }, []);

  const [fullName, setFullName] = React.useState('');
  const [companyName, setCompanyName] = React.useState('');
  const [city, setCity] = React.useState('بغداد');
  const [phone, setPhone] = React.useState('');
  const [warehouseCountRaw, setWarehouseCountRaw] = React.useState('1');
  const [notes, setNotes] = React.useState('');
  const [website, setWebsite] = React.useState('');
  const [demoError, setDemoError] = React.useState('');
  const [demoErrorField, setDemoErrorField] = React.useState<string | null>(null);
  const [demoSuccess, setDemoSuccess] = React.useState<{ requestId?: string; message: string } | null>(
    null,
  );
  const [submittingDemo, setSubmittingDemo] = React.useState(false);
  const demoInFlightRef = React.useRef(false);

  const whatsApp = React.useMemo(() => getWhatsAppConfig(), []);

  const failField = (fieldId: string, message: string) => {
    setDemoErrorField(fieldId);
    setDemoError(message);
    document.getElementById(fieldId)?.focus();
  };

  const fieldProps = (fieldId: string) => ({
    id: fieldId,
    'aria-invalid': demoErrorField === fieldId || undefined,
    'aria-describedby': demoErrorField === fieldId ? 'demoErr' : undefined,
    className: 'min-h-11 text-[16px] sm:text-[14px]',
  });

  const errorFor = (fieldId: string | null) =>
    demoError && demoErrorField === fieldId ? (
      <span id="demoErr" role="alert" className="text-[12.5px] font-semibold text-danger">
        {demoError}
      </span>
    ) : null;

  const handleOpenDemo = () => {
    setDemoError('');
    setDemoErrorField(null);
    setDemoSuccess(null);
    setDemoOpen(true);
  };

  const handleSubmitDemo = async (e: React.FormEvent) => {
    e.preventDefault();
    if (demoInFlightRef.current || submittingDemo) return;

    const cleanName = fullName.trim();
    const cleanCompany = companyName.trim();
    const cleanCity = city.trim();
    const cleanPhone = normalizeNumericInput(phone);
    const whCount = parseNormalizedNumber(warehouseCountRaw);

    if (cleanName.length < 2) {
      failField('demoFullName', 'يرجى إدخال الاسم الكامل.');
      return;
    }
    if (cleanCompany.length < 2) {
      failField('demoCompany', 'يرجى إدخال اسم الشركة أو المكتب التجاري.');
      return;
    }
    if (cleanCity.length < 2) {
      failField('demoCity', 'يرجى إدخال المحافظة أو المدينة.');
      return;
    }
    if (cleanPhone.replace(/\D/g, '').length < 7) {
      failField('demoPhone', 'يرجى إدخال رقم هاتف صحيح (7 أرقام على الأقل).');
      return;
    }
    if (!Number.isInteger(whCount) || whCount < 1 || whCount > 100) {
      failField('demoWarehouses', 'عدد المخازن يجب أن يكون رقماً صحيحاً بين 1 و 100.');
      return;
    }

    demoInFlightRef.current = true;
    setSubmittingDemo(true);
    setDemoError('');
    setDemoErrorField(null);

    try {
      const result = await apiSubmitDemoRequest({
        fullName: cleanName,
        companyName: cleanCompany,
        city: cleanCity,
        phone: cleanPhone,
        warehouseCount: whCount,
        notes: notes.trim() || undefined,
        website: website || undefined,
      });
      setDemoSuccess({ requestId: result.requestId, message: result.message });
      setFullName('');
      setCompanyName('');
      setPhone('');
      setNotes('');
    } catch (err) {
      setDemoError(err instanceof Error ? err.message : 'تعذر إرسال الطلب حالياً.');
    } finally {
      demoInFlightRef.current = false;
      setSubmittingDemo(false);
    }
  };

  return (
    <div ref={rootRef} id="view-landing" className="tc-home" data-theme={light ? 'light' : 'dark'}>
      <header className="home-header">
        <div className="home-shell">
          <div className="home-brand">
            <span className="home-mark" aria-hidden="true">TC</span>
            <span>
              تريدكور
              <span className="home-brand-latin"><i aria-hidden="true" />TradeCore</span>
            </span>
          </div>

          <nav aria-label="روابط الصفحة الرئيسية" className="home-nav">
            <a href="#preview" aria-current={activeLink === 'preview' ? 'location' : undefined}>واجهة النظام</a>
            <a href="#features" aria-current={activeLink === 'features' ? 'location' : undefined}>المميزات</a>
          </nav>

          <div className="home-actions">
            <button
              type="button"
              id="landingThemeToggle"
              className="home-btn home-icon-btn"
              aria-pressed={light}
              onClick={onToggleTheme}
              aria-label={light ? 'تبديل للوضع الداكن' : 'تبديل للوضع الفاتح'}
            >
              {light ? <Moon aria-hidden="true" /> : <Sun aria-hidden="true" />}
            </button>
            <button type="button" id="goToLoginBtn" className="home-btn" onClick={onGoToLogin}>تسجيل الدخول</button>
            <button type="button" id="openDemoModalBtn" className="home-btn home-btn-primary" onClick={handleOpenDemo}>ابدأ الآن</button>
          </div>
        </div>
      </header>

      <main>
        <section className="home-hero" aria-labelledby="homeTitle">
          <div className="home-shell home-hero-grid">
            <div className="home-copy">
              <span className="home-pill">
                <Sparkle aria-hidden="true" />
                النظام المتكامل لإدارة الجملة والمخازن في العراق
              </span>
              <h1 id="homeTitle" className="home-title">
                تجارتك ومخزونك وديونك
                <span>في نظام واحد واضح</span>
              </h1>
              <p className="home-lede">
                لشركات الجملة والمستودعات في العراق: يفصل تريدكور دفاتر الدينار العراقي عن الدولار، ويتابع
                المخازن المتعددة وفواتير الجملة وذمم العملاء بصلاحيات واضحة لكل موظف.
              </p>
              <div className="home-cta">
                <button type="button" id="heroStartBtn" className="home-btn home-btn-primary" onClick={handleOpenDemo}>
                  ابدأ الآن
                  <ArrowLeft aria-hidden="true" />
                </button>
                <button type="button" id="heroLoginBtn" className="home-btn" onClick={onGoToLogin}>تسجيل الدخول</button>
              </div>
              {whatsApp.configured && whatsApp.url && (
                <a id="whatsappCtaLink" className="home-whatsapp" href={whatsApp.url} target="_blank" rel="noopener noreferrer">
                  <MessageCircle size={16} aria-hidden="true" />
                  تواصل عبر واتساب
                </a>
              )}
              <ul className="home-checks">
                {CHECKS.map((item) => (
                  <li key={item}><Check aria-hidden="true" />{item}</li>
                ))}
              </ul>
            </div>

            <div id="preview" className="home-stage" role="group" aria-label="معاينة واجهة تريدكور ببيانات تجريبية">
              <div className="home-glow" aria-hidden="true" />
              <div className="home-stage-in">
                <div id="heroPose">
                  <div id="heroTilt">
                    <HeroDashboard />
                  </div>
                </div>
              </div>
            </div>
          </div>
        </section>

        <section id="features" aria-labelledby="featuresTitle" className="home-features home-shell">
          <div className="home-rule">
            <h2 id="featuresTitle">مميزات النظام</h2>
            <i aria-hidden="true" />
          </div>
          <ul className="home-features-list">
            {FEATURES.map(({ icon: Icon, title, desc, points }) => (
              <li key={title} className="home-feature">
                <div className="home-feature-head">
                  <span className="home-feature-icon"><Icon aria-hidden="true" /></span>
                  <div>
                    <h3>{title}</h3>
                    <p>{desc}</p>
                  </div>
                </div>
                <ul>
                  {points.map((point) => (
                    <li key={point}><Check aria-hidden="true" />{point}</li>
                  ))}
                </ul>
              </li>
            ))}
          </ul>
        </section>
      </main>

      <footer className="home-footer">تريدكور (TradeCore) · تطوير CodeHash — نظام إدارة تجارة الجملة والمخازن</footer>

      {/* Request Demo Modal */}
      <AppDialog
        open={demoOpen}
        onOpenChange={setDemoOpen}
        title="طلب عرض تجريبي لنظام تريدكور"
        mode="modal"
        widthClassName={`tc-home-dialog ${light ? '' : 'is-dark'} max-w-[480px]`}
        contentId="demoDialog"
        footer={
          demoSuccess ? (
            <Button variant="primary" onClick={() => setDemoOpen(false)}>
              تم، إغلاق
            </Button>
          ) : (
            <>
              <Button onClick={() => setDemoOpen(false)} className="min-h-11 px-4">إلغاء</Button>
              <Button
                id="submitDemoRequestBtn"
                type="submit"
                form="demoRequestForm"
                variant="primary"
                disabled={submittingDemo}
                className="min-h-11 px-5"
              >
                {submittingDemo ? 'جارٍ الإرسال...' : 'إرسال الطلب'}
              </Button>
            </>
          )
        }
      >
        {demoSuccess ? (
          <div
            id="demoSuccessBox"
            className="flex flex-col items-center gap-2.5 rounded-[10px] border border-ok/40 bg-ok-soft p-5 text-center"
          >
            <CheckCircle2 className="h-9 w-9 text-ok" aria-hidden="true" />
            <div className="text-[15px] font-extrabold text-ok">{demoSuccess.message}</div>
            {demoSuccess.requestId && (
              <div className="text-[12px] text-ink-2">
                رقم المرجع: <strong className="num">{demoSuccess.requestId}</strong>
              </div>
            )}
          </div>
        ) : (
          <form id="demoRequestForm" onSubmit={handleSubmitDemo} className="flex flex-col gap-3" noValidate>
            {/* Hidden honeypot field against automated spam */}
            <input
              type="text"
              name="website"
              tabIndex={-1}
              autoComplete="off"
              aria-hidden="true"
              value={website}
              onChange={(e) => setWebsite(e.target.value)}
              className="hidden"
            />
            <div className="flex flex-col gap-1">
              <label htmlFor="demoFullName" className="text-[12.5px] font-semibold text-ink-2">
                الاسم الكامل
              </label>
              <Input
                {...fieldProps('demoFullName')}
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
                placeholder="مثال: علي عبد الكريم"
              />
              {errorFor('demoFullName')}
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="demoCompany" className="text-[12.5px] font-semibold text-ink-2">
                اسم الشركة / المكتب التجاري
              </label>
              <Input
                {...fieldProps('demoCompany')}
                value={companyName}
                onChange={(e) => setCompanyName(e.target.value)}
                placeholder="مثال: شركة الرافدين للجملة"
              />
              {errorFor('demoCompany')}
            </div>
            <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
              <div className="flex flex-col gap-1">
                <label htmlFor="demoCity" className="text-[12.5px] font-semibold text-ink-2">
                  المحافظة / المدينة
                </label>
                <Input
                  {...fieldProps('demoCity')}
                  value={city}
                  onChange={(e) => setCity(e.target.value)}
                />
                {errorFor('demoCity')}
              </div>
              <div className="flex flex-col gap-1">
                <label htmlFor="demoWarehouses" className="text-[12.5px] font-semibold text-ink-2">
                  عدد المخازن
                </label>
                <Input
                  {...fieldProps('demoWarehouses')}
                  dir="ltr"
                  type="text"
                  inputMode="numeric"
                  value={warehouseCountRaw}
                  onChange={(e) => setWarehouseCountRaw(e.target.value)}
                />
                {errorFor('demoWarehouses')}
              </div>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="demoPhone" className="text-[12.5px] font-semibold text-ink-2">
                رقم الهاتف (يدعم الأرقام العربية والإنجليزية)
              </label>
              <Input
                {...fieldProps('demoPhone')}
                dir="ltr"
                type="tel"
                value={phone}
                onChange={(e) => setPhone(e.target.value)}
                placeholder="07701234567 أو ٠٧٧٠١٢٣٤٥٦٧"
              />
              {errorFor('demoPhone')}
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="demoNotes" className="text-[12.5px] font-semibold text-ink-2">
                ملاحظات إضافية (اختياري)
              </label>
              <Input
                id="demoNotes"
                className="min-h-11 text-[16px] sm:text-[14px]"
                value={notes}
                onChange={(e) => setNotes(e.target.value)}
                placeholder="نوع النشاط أو عدد المستخدمين"
              />
            </div>
            {errorFor(null)}
          </form>
        )}
      </AppDialog>
    </div>
  );
}
