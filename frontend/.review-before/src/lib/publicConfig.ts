const PLACEHOLDER_NUMBERS = new Set([
  '07700000000',
  '7700000000',
  '9647700000000',
  '07800000000',
  '7800000000',
  '9647800000000',
]);

export interface WhatsAppConfig {
  configured: boolean;
  url: string | null;
}

export function resolveWhatsAppConfig(
  rawNumber: string | undefined,
  rawMessage?: string,
): WhatsAppConfig {
  const digits = (rawNumber ?? '').replace(/\D+/g, '');
  if (!digits || digits.length < 8 || PLACEHOLDER_NUMBERS.has(digits)) {
    return { configured: false, url: null };
  }
  const message =
    (rawMessage ?? '').trim() ||
    'مرحباً فريق تريدكور، نرغب في حجز عرض تجريبي لمنظومة الجملة والمخازن.';
  return {
    configured: true,
    url: `https://wa.me/${digits}?text=${encodeURIComponent(message)}`,
  };
}

export function getWhatsAppConfig(): WhatsAppConfig {
  return resolveWhatsAppConfig(
    import.meta.env.VITE_WHATSAPP_NUMBER,
    import.meta.env.VITE_WHATSAPP_MESSAGE,
  );
}
