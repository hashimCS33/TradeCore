import * as React from 'react';
import { cva, type VariantProps } from 'class-variance-authority';
import { cn } from '@/lib/utils';

const buttonVariants = cva(
  'inline-flex items-center justify-center gap-1.5 rounded-[var(--radius-control)] border font-semibold cursor-pointer transition-[background-color,border-color,box-shadow,transform] duration-200 hover:-translate-y-px active:translate-y-0 disabled:pointer-events-none disabled:opacity-50',
  {
    variants: {
      variant: {
        default: 'border-border-strong bg-surface text-ink hover:border-primary hover:bg-surface-sub',
        primary: 'border-primary-fill bg-primary-fill text-primary-ink shadow-[0_10px_24px_-12px_var(--color-primary-fill)] hover:bg-primary-hover',
        danger: 'border-danger-fill bg-danger-fill text-primary-ink hover:opacity-90',
        ghost: 'border-transparent bg-transparent text-muted hover:bg-surface-sub hover:text-ink',
      },
      size: {
        default: 'min-h-[40px] px-4 py-2 text-[13px]',
        sm: 'min-h-[34px] px-3 py-1 text-[12.5px]',
        icon: 'h-10 w-10 p-0',
      },
    },
    defaultVariants: {
      variant: 'default',
      size: 'default',
    },
  },
);

export interface ButtonProps
  extends React.ButtonHTMLAttributes<HTMLButtonElement>,
    VariantProps<typeof buttonVariants> {}

export const Button = React.forwardRef<HTMLButtonElement, ButtonProps>(
  ({ className, variant, size, type = 'button', ...props }, ref) => (
    <button
      ref={ref}
      type={type}
      className={cn(buttonVariants({ variant, size, className }))}
      {...props}
    />
  ),
);
Button.displayName = 'Button';
