const vietnamTimeZone = 'Asia/Ho_Chi_Minh';

function utcDate(value: string): Date {
  // MySQL datetime values from older API versions have no UTC suffix.
  return new Date(/(?:Z|[+-]\d{2}:?\d{2})$/i.test(value) ? value : `${value}Z`);
}

export function formatFormDate(value: string, language: string): string {
  const date = utcDate(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat(language === 'vi' ? 'vi-VN' : 'en-GB', {
    dateStyle: 'medium', timeStyle: 'short', timeZone: vietnamTimeZone,
  }).format(date);
}

export function vietnamDateInput(value?: string | null): string {
  if (!value) return '';
  const date = utcDate(value);
  if (Number.isNaN(date.getTime())) return '';
  // Vietnam is UTC+7, without daylight saving time.
  return new Date(date.getTime() + 7 * 60 * 60 * 1000).toISOString().slice(0, 16);
}

export function vietnamDateToUtc(value: string): string | null {
  return value ? new Date(`${value}+07:00`).toISOString() : null;
}
