import * as React from 'react';
import { useGSAP } from '@gsap/react';
import gsap from 'gsap';
import { ScrollTrigger } from 'gsap/ScrollTrigger';
import { DawnScene } from '@/components/story/DawnScene';
import { StockScene } from '@/components/story/StockScene';
import '@/components/story/story.css';

gsap.registerPlugin(useGSAP, ScrollTrigger);

const DISPLAY_FONT = 'https://fonts.googleapis.com/css2?family=Reem+Kufi:wght@500;700&display=swap';
const MOTION = '(prefers-reduced-motion: no-preference)';
const WIDE = '(min-width: 900px)';

/** Prototype of the cinematic landing page at /story (scenes 0-1). The page at / is unchanged. */
export default function StoryPage() {
  const root = React.useRef<HTMLDivElement>(null);
  const [playVideo] = React.useState(() => window.matchMedia(MOTION).matches && window.matchMedia(WIDE).matches);

  useGSAP(
    () => {
      const mm = gsap.matchMedia();
      mm.add({ motion: MOTION, wide: WIDE }, (context) => {
        const { motion, wide } = context.conditions as { motion: boolean; wide: boolean };
        if (!motion) return;

        gsap.fromTo('.story-stream i', { scaleY: 0 }, { scaleY: 1, ease: 'none', scrollTrigger: { start: 0, end: 'max', scrub: true } });

        if (wide) {
          gsap
            .timeline({
              defaults: { ease: 'none' },
              scrollTrigger: {
                trigger: '.story-dawn',
                start: 'top top',
                end: '+=140%',
                pin: true,
                scrub: 0.6,
                // The clip starts as the shutter moves, once, so it is not spent behind a closed door.
                onUpdate: (self) => {
                  const video = root.current?.querySelector('video');
                  if (video && self.progress > 0.05 && video.paused && !video.ended) void video.play().catch(() => {});
                },
              },
            })
            .fromTo('.story-shutter', { yPercent: 0 }, { yPercent: -118, duration: 3, ease: 'power2.inOut' })
            .fromTo('.story-view', { scale: 1.18 }, { scale: 1, duration: 4 }, 0)
            .to('.story-hint', { autoAlpha: 0, duration: 0.4 }, 0)
            .to('.story-dawn-copy', { yPercent: -18, autoAlpha: 0, duration: 1 }, 3.2)
            .to('.story-view', { autoAlpha: 0.15, duration: 1 }, 3.4);
        } else {
          gsap.fromTo('.story-shutter', { yPercent: 0 }, { yPercent: -118, duration: 1.6, delay: 0.4, ease: 'expo.inOut' });
        }

        // The shipment arrives as the stock scene comes into view.
        gsap.fromTo(
          '.story-stack .story-box',
          { y: -220, autoAlpha: 0 },
          {
            y: 0,
            autoAlpha: 1,
            ease: 'power3.out',
            stagger: 0.08,
            scrollTrigger: { trigger: '.story-stock', start: 'top 85%', end: 'top 10%', scrub: 0.4 },
          },
        );
      });
    },
    { scope: root },
  );

  React.useEffect(() => {
    document.title = 'تريدكور — يوم تاجر';
  }, []);

  return (
    <div ref={root} className="story">
      <link rel="stylesheet" href={DISPLAY_FONT} precedence="default" />
      <header className="story-header">
        <strong>تريدكور</strong>
        <nav aria-label="روابط الموقع">
          <a href="/">الصفحة الرئيسية</a>
          <a href="/login">تسجيل الدخول</a>
        </nav>
      </header>
      <div className="story-streams" aria-hidden="true">
        <span className="story-stream story-stream-iqd"><i /></span>
        <span className="story-stream story-stream-usd"><i /></span>
      </div>
      <main>
        <DawnScene playVideo={playVideo} />
        <StockScene />
        <section className="story-next" aria-labelledby="nextTitle">
          <h2 id="nextTitle">الظهر: تخرج الكرتونة بفاتورة</h2>
          <p>هذه نسخة أولى من القصة. مشهدا الفاتورة والتحصيل قيد الإعداد.</p>
          <a className="story-button story-button-primary" href="/">اطلب عرضاً تجريبياً</a>
        </section>
      </main>
    </div>
  );
}
