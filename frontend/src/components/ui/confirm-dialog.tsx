import { Button } from '@/components/ui/button';
import { AppDialog } from '@/components/ui/dialog';

export interface ConfirmDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  body: string;
  confirmLabel?: string;
  onConfirm: () => void;
}

export function ConfirmDialog({
  open,
  onOpenChange,
  title,
  body,
  confirmLabel = 'تأكيد وتنفيذ',
  onConfirm,
}: ConfirmDialogProps) {
  return (
    <AppDialog
      open={open}
      onOpenChange={onOpenChange}
      title={title}
      mode="modal"
      widthClassName="max-w-[440px]"
      contentId="confirmModal"
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>تراجع</Button>
          <Button
            id="confirmOkBtn"
            variant="danger"
            onClick={() => {
              onConfirm();
              onOpenChange(false);
            }}
          >
            {confirmLabel}
          </Button>
        </>
      }
    >
      <p id="confirmBody" className="m-0 text-[13px] text-ink-2">
        {body}
      </p>
    </AppDialog>
  );
}
