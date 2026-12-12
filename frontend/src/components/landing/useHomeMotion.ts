import type { RefObject } from 'react';
import { useGSAP } from '@gsap/react';
import gsap from 'gsap';
import { ScrollTrigger } from 'gsap/ScrollTrigger';
import { formatAmount } from './HeroDashboard';

gsap.registerPlugin(useGSAP, ScrollTrigger);

const POSE = { transformPerspective: 1800, rotationY: 9, rotationX: 2, skewX: 4.5, scale: 1 };

/** All homepage motion. Without it (reduced motion) the markup already shows the final state. */
export function useHomeMotion(root: RefObject<HTMLDivElement | null>) {
  useGSAP(
    () => {
      const mm = gsap.matchMedia();
      mm.add(
        {
          motion: '(prefers-reduced-motion: no-preference)',
          wide: '(min-width: 1024px)',
          mouse: '(pointer: fine)',
        },
        (context) => {
          const { motion, wide, mouse } = context.conditions as Record<string, boolean>;
          if (!motion) return;
          const el = root.current!;
          const q = gsap.utils.selector(el);

          // Entrance: copy rises, the screen swings into its pose, then the data arrives.
          const intro = gsap.timeline({ defaults: { ease: 'expo.out' } });
          intro
            .from(q('.home-copy > *'), { y: 34, autoAlpha: 0, duration: 1, stagger: 0.09 })
            .from(q('.home-stage-in'), { autoAlpha: 0, y: 90, rotationX: 18, rotationY: 14, transformPerspective: 1800, duration: 1.5 }, 0.1)
            .fromTo(q('.chart-line'), { strokeDasharray: 1, strokeDashoffset: 1 }, { strokeDashoffset: 0, duration: 1.6, ease: 'power2.inOut', stagger: 0.07 }, 0.45)
            .from(q('.chart-area'), { autoAlpha: 0, duration: 0.9 }, 1.1)
            .from(q('.chart-bar'), { scaleX: 0, duration: 0.9, stagger: 0.08 }, 0.9)
            .fromTo(q('.gauge-fill'), { strokeDashoffset: 1 }, { strokeDashoffset: 0.24, duration: 1.4, ease: 'power3.out' }, 0.9);

          q('[data-count]').forEach((node) => {
            const element = node as HTMLElement;
            const target = Number(element.dataset.count);
            const currency = element.dataset.currency as 'IQD' | 'USD';
            const state = { value: 0 };
            element.textContent = formatAmount(0, currency);
            intro.to(
              state,
              {
                value: target,
                duration: 1.5,
                ease: 'power3.out',
                onUpdate: () => {
                  element.textContent = formatAmount(state.value, currency);
                },
              },
              0.5,
            );
          });

          gsap.from(q('.home-rule i'), { scaleX: 0, duration: 1.2, ease: 'expo.out', scrollTrigger: { trigger: q('#features')[0], start: 'top 80%' } });
          gsap.from(q('.home-feature'), {
            y: 70,
            autoAlpha: 0,
            rotationX: -14,
            transformPerspective: 1200,
            duration: 1,
            ease: 'expo.out',
            stagger: 0.12,
            scrollTrigger: { trigger: q('.home-features-list')[0], start: 'top 99%' },
          });

          // Neither of these changes the first frame, and both measure the page, so they wait for an idle moment.
          let removeTilt: (() => void) | undefined;
          const setUpLater = () =>
            context.add(() => {
            // Scroll: the screen turns to face the visitor, grows and lingers while the page moves on.
            gsap
              .timeline({
                scrollTrigger: { trigger: q('.home-hero')[0], start: 'top 64px', end: wide ? '+=65%' : '+=45%', scrub: 0.5 },
                defaults: { ease: 'none' },
              })
              .fromTo(q('#heroPose'), wide ? POSE : { ...POSE, rotationY: 5, rotationX: 0, skewX: 2 }, { transformPerspective: 1800, rotationY: 0, rotationX: 0, skewX: 0, scale: wide ? 1.07 : 1 }, 0)
              .to(q('.home-stage'), { y: wide ? 140 : 0 }, 0)
              .to(q('.home-glow'), { scale: 1.3, opacity: 1 }, 0)
              .to(q('.home-copy'), { y: wide ? -40 : 0 }, 0);

            if (!mouse) return;
            const tilt = q('#heroTilt')[0] as HTMLElement;
            gsap.set(tilt, { transformPerspective: 1800 });
            const rotateY = gsap.quickTo(tilt, 'rotationY', { duration: 0.6, ease: 'power3.out' });
            const rotateX = gsap.quickTo(tilt, 'rotationX', { duration: 0.6, ease: 'power3.out' });
            const hero = q('.home-hero')[0] as HTMLElement;
            const onMove = (event: PointerEvent) => {
              const x = event.clientX / window.innerWidth - 0.5;
              const y = event.clientY / window.innerHeight - 0.5;
              rotateY(x * 12);
              rotateX(y * -9);
              tilt.style.setProperty('--glare-x', `${(x + 0.5) * 100}%`);
              tilt.style.setProperty('--glare-y', `${(y + 0.5) * 100}%`);
            };
            const onLeave = () => {
              rotateY(0);
              rotateX(0);
            };
            hero.addEventListener('pointermove', onMove);
            hero.addEventListener('pointerleave', onLeave);
            removeTilt = () => {
              hero.removeEventListener('pointermove', onMove);
              hero.removeEventListener('pointerleave', onLeave);
            };
            });
          const idle = typeof window.requestIdleCallback === 'function';
          const handle = idle ? window.requestIdleCallback(setUpLater, { timeout: 600 }) : window.setTimeout(setUpLater, 200);
          return () => {
            if (idle) window.cancelIdleCallback(handle);
            else window.clearTimeout(handle);
            removeTilt?.();
          };
        },
      );
    },
    { scope: root },
  );
}
