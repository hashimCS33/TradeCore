export function normalizeNumericInput(raw: string): string {
  if (!raw) return '';
  let out = '';
  for (let i = 0; i < raw.length; i++) {
    const code = raw.charCodeAt(i);
    if (code >= 0x0660 && code <= 0x0669) out += String.fromCharCode(48 + (code - 0x0660));
    else if (code >= 0x06f0 && code <= 0x06f9) out += String.fromCharCode(48 + (code - 0x06f0));
    else if (code === 0x066b) out += '.';
    else if (code === 0x066c || raw[i] === ',') continue;
    else out += raw[i];
  }
  return out.trim();
}

export function parseNormalizedNumber(raw: string | number): number {
  if (typeof raw === 'number') return raw;
  const normalized = normalizeNumericInput(raw);
  if (normalized === '') return NaN;
  return Number(normalized);
}
