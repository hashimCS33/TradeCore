import * as React from 'react';
import * as RadixDialog from '@radix-ui/react-dialog';
import { X } from 'lucide-react';
import { cn } from '@/lib/utils';
import { Button } from '@/components/ui/button';

export interface AppDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description?: string;
  mode?: 'modal' | 'sheet';
  widthClassName?: string;
  triggerRef?: React.RefObject<HTMLElement | null>;
  children: React.ReactNode;
  footer?: React.ReactNode;
  contentId?: string;
  printable?: boolean;
}

export function AppDialog({
  open,
  onOpenChange,
  title,
  description,
  mode = 'modal',
  widthClassName,
  triggerRef,
  children,
  footer,
  contentId,
  printable = false,
}: AppDialogProps) {
  return (
    <RadixDialog.Root open={open} onOpenChange={onOpenChange}>
      <RadixDialog.Portal>
        <RadixDialog.Overlay className="app-overlay print-hide fixed inset-0 z-50 bg-black/60 backdrop-blur-sm" />
        <RadixDialog.Content
          id={contentId}
          aria-describedby={description ? undefined : undefined}
          onCloseAutoFocus={(event) => {
            if (triggerRef?.current) {
              event.preventDefault();
              const target = triggerRef.current;
              requestAnimationFrame(() => target.focus());
            }
          }}
          className={cn(
            'app-dialog fixed z-50 flex flex-col overflow-hidden border border-border bg-surface text-ink shadow-[var(--shadow-elevated)] outline-none',
            printable && 'print-document-dialog',
            mode === 'sheet'
              ? 'inset-y-0 left-0 h-full w-full max-w-[500px] rounded-none border-y-0 border-l-0'
              : 'top-1/2 left-1/2 max-h-[90vh] w-[calc(100%-24px)] max-w-[460px] -translate-x-1/2 -translate-y-1/2 rounded-[var(--radius-panel)]',
            widthClassName,
          )}
        >
          <div className="flex items-center justify-between gap-2 border-b border-border px-4 py-3.5">
            <div>
              <RadixDialog.Title className="m-0 text-[16px] font-extrabold text-ink">
                {title}
              </RadixDialog.Title>
              {description ? (
                <RadixDialog.Description className="m-0 mt-0.5 text-[12px] text-muted">
                  {description}
                </RadixDialog.Description>
              ) : (
                <RadixDialog.Description className="sr-only">{title}</RadixDialog.Description>
              )}
            </div>
            <RadixDialog.Close asChild>
              <Button size="sm" className="print-hide" aria-label={`إغلاق ${title}`}>
                <X className="h-3.5 w-3.5" aria-hidden="true" />
              </Button>
            </RadixDialog.Close>
          </div>
          <div className={cn('flex flex-1 flex-col gap-3 overflow-y-auto px-4 py-4', printable && 'print-document-body')}>
            {children}
          </div>
          {footer && (
            <div className="print-hide flex flex-wrap items-center justify-between gap-2 border-t border-border bg-surface-sub px-4 py-3">
              {footer}
            </div>
          )}
        </RadixDialog.Content>
      </RadixDialog.Portal>
    </RadixDialog.Root>
  );
}
