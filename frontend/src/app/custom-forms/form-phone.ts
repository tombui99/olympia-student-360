export function internationalPhone(number: string, callingCode: string): string {
  const trimmed = number.trim();
  if (!trimmed) return '';
  const digits = trimmed.replace(/\D/g, '');
  // Also accept an international number pasted into the national-number field.
  if (trimmed.startsWith('+')) return `+${digits}`;
  if (trimmed.startsWith('00')) return `+${digits.slice(2)}`;
  const code = callingCode.replace(/\D/g, '');
  const national = code === '84' ? digits.replace(/^0/, '') : digits;
  return `+${code}${national}`;
}
