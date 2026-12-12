// A comma is a thousands separator only in these positions: 1,500 or 1,234,567.5
const GROUPED_NUMBER = /^[+-]?[1-9]\d{0,2}(,\d{3})+(\.\d*)?$/;

/**
 * Normalizes Arabic-Indic (٠-٩), Extended Arabic-Indic/Persian (۰-۹),
 * Arabic decimal separator (٫), and grouping separators (٬ / ,)
 * into clean ASCII numeric strings for validation and submission.
 * A comma anywhere else is kept, so the value fails validation: dropping it
 * would turn a decimal comma such as 12,50 into 1250.
 */
export function normalizeNumericInput(raw: string): string {
  if (!raw) return '';
  let out = '';
  for (let i = 0; i < raw.length; i++) {
    const code = raw.charCodeAt(i);
    if (code >= 0x0660 && code <= 0x0669) {
      out += String.fromCharCode(48 + (code - 0x0660));
    } else if (code >= 0x06f0 && code <= 0x06f9) {
      out += String.fromCharCode(48 + (code - 0x06f0));
    } else if (code === 0x066b) {
      out += '.';
    } else if (code === 0x066c) {
      out += ',';
    } else {
      out += raw[i];
    }
  }
  const trimmed = out.trim();
  return GROUPED_NUMBER.test(trimmed) ? trimmed.replace(/,/g, '') : trimmed;
}

export function parseNormalizedNumber(raw: string | number): number {
  if (typeof raw === 'number') return raw;
  const normalized = normalizeNumericInput(raw);
  if (normalized === '') return NaN;
  return Number(normalized);
}
