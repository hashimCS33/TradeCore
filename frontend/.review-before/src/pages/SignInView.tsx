import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

// The same sample screen as the homepage, loaded only where it is shown.
const Showcase = React.lazy(() => import('@/components/landing/SignInShowcase'));

export interface SignInViewProps {
  onSignIn: (email: string, password: string) => Promise<{ ok: boolean; error?: string }>;
  onBackToLanding?: () => void;
}

export function SignInView({ onSignIn, onBackToLanding }: SignInViewProps) {
  const [email, setEmail] = React.useState('');
  const [password, setPassword] = React.useState('');
  const [error, setError] = React.useState('');
  const [submitting, setSubmitting] = React.useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!email.trim() || !email.includes('@')) {
      setError('يرجى إدخال بريد إلكتروني صحيح.');
      return;
    }
    if (!password) {
      setError('يرجى إدخال كلمة المرور.');
      return;
    }

    setError('');
    setSubmitting(true);
    try {
      const result = await onSignIn(email.trim(), password);
      if (!result.ok) {
        setError(result.error ?? 'تعذر تسجيل الدخول. تحقق من البريد الإلكتروني وكلمة المرور.');
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <section id="view-auth" aria-label="تسجيل الدخول" className="mx-auto grid w-full max-w-[1280px] items-center gap-12 px-4 py-6 lg:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
      <div className="auth-card mx-auto w-full max-w-[440px] rounded-[var(--radius-panel)] border border-border bg-surface p-7 shadow-[var(--shadow-elevated)] sm:p-9">
        <div className="mb-7">
          <span aria-hidden="true" className="mb-5 grid h-11 w-11 place-items-center rounded-[var(--radius-control)] border-[1.5px] border-primary-fill text-[14px] font-extrabold text-ink shadow-[0_8px_26px_-8px_var(--color-primary-fill)]">TC</span>
          <h1 className="m-0 text-[22px] font-extrabold text-ink">تسجيل الدخول — TradeCore</h1>
          <p className="m-0 mt-2 text-[13px] leading-[1.9] text-muted">
            جلسة آمنة محمية بملف تعريف مشفّر — خروج فوري عند إيقاف الحساب · تطوير CodeHash
          </p>
        </div>
          <form onSubmit={handleSubmit} className="flex flex-col gap-4" noValidate>
            <div className="flex flex-col gap-1">
              <label htmlFor="loginEmail" className="text-[12.5px] font-semibold text-ink-2">
                البريد الإلكتروني
              </label>
              <Input
                id="loginEmail"
                dir="ltr"
                type="email"
                autoComplete="username"
                placeholder="owner@tradecore.local"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                aria-invalid={Boolean(error)}
                aria-describedby={error ? 'loginErr' : undefined}
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loginPass" className="text-[12.5px] font-semibold text-ink-2">
                كلمة المرور
              </label>
              <Input
                id="loginPass"
                dir="ltr"
                type="password"
                autoComplete="current-password"
                placeholder="••••••••••••"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                aria-invalid={Boolean(error)}
                aria-describedby={error ? 'loginErr' : undefined}
              />
            </div>
            {error && (
              <span id="loginErr" role="alert" className="text-[12px] font-semibold text-danger">
                {error}
              </span>
            )}
            <Button type="submit" variant="primary" disabled={submitting} className="w-full py-2.5">
              {submitting ? 'جارٍ التحقق...' : 'دخول إلى مساحة الشركة'}
            </Button>
            {onBackToLanding && (
              <button
                type="button"
                onClick={onBackToLanding}
                className="cursor-pointer text-center text-[12.5px] font-semibold text-primary hover:underline"
              >
                العودة إلى الصفحة التعريفية
              </button>
            )}
          </form>
      </div>

      <div className="auth-showcase hidden lg:block" aria-hidden="true">
        <React.Suspense fallback={null}>
          <Showcase />
        </React.Suspense>
      </div>
    </section>
  );
}
