import { GuideChapter } from './user-guide.service';

export function guideSearch(value: string): string {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[đĐ]/g, 'd').toLocaleLowerCase().trim();
}

export function chapterText(chapter: GuideChapter): string { return chapter.content.ops.map(op => op.insert).join(''); }

export function filterChapters(chapters: GuideChapter[], search: string): GuideChapter[] {
  const term = guideSearch(search);
  return term ? chapters.filter(chapter => guideSearch(`${chapter.title} ${chapterText(chapter)}`).includes(term)) : chapters;
}

export function guideDraftError(chapters: GuideChapter[]): string | null {
  if (!chapters.length || chapters.length > 64) return 'guide.topicsLimit';
  if (chapters.some(chapter => !chapter.title.trim() || chapter.title.trim().length > 160 || !chapterText(chapter).trim())) return 'guide.contentRequired';
  if (chapters.reduce((total, chapter) => total + chapterText(chapter).length, 0) > 200_000) return 'guide.tooLong';
  return null;
}

export function safeGuideLink(value: string): boolean {
  if (!value || value.length > 2000 || /[\u0000-\u001f\u007f\\]/.test(value)) return false;
  if (value.startsWith('/') && !value.startsWith('//')) return true;
  try { return ['https:', 'http:', 'mailto:'].includes(new URL(value).protocol); } catch { return false; }
}
