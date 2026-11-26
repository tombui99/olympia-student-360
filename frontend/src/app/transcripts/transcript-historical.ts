import { formatTranscriptScore } from './grading-scale';
import { isPassFail } from './transcript-display';
import type { SchoolTranscriptGrade, TranscriptHistoricalSubject, TranscriptSubject, TranscriptYearRecord } from './transcripts.service';

export const HISTORICAL_SCALES = ['ten-point', 'percentage', 'letter', 'gpa'] as const;
const letters: Record<string, number> = { 'A+': 95, A: 90, 'A-': 80, 'B+': 75, B: 70, 'B-': 65,
  'C+': 60, C: 55, 'C-': 50, 'D+': 45, D: 40, 'D-': 0 };
export const IB_PREDICTION = /^(?:[1-7][+-]?|[A-E]|Pass|Fail)$/;
export const IB_TERM = /^(?:[1-6](?:\.5)?|7|[A-E]|Pass|Fail)$/;

export function historicalScore(value: string | null | undefined, scale: string): number | null {
  if (!value) return null;
  if (value === 'Pass') return 100;
  if (value === 'Fail') return 0;
  if (scale === 'letter') return letters[value] ?? null;
  if (!/^\d+(?:\.\d+)?$/.test(value)) return null;
  const number = Number(value);
  if (scale === 'ten-point') return number >= 0 && number <= 10 ? number * 10 : null;
  if (scale === 'percentage') return number >= 0 && number <= 100 ? number : null;
  return scale === 'gpa' ? Object.values(letters).find(score => Number(formatTranscriptScore(score, 'gpa')) === number) ?? null : null;
}

export function historicalRowError(row: TranscriptHistoricalSubject): string | null {
  if (!/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,99}$/.test(row.subjectCode) || !row.subjectName.trim() || row.subjectName.length > 255 ||
    /[\u0000-\u001f\u007f]/.test(row.subjectName) || !HISTORICAL_SCALES.includes(row.scale) ||
    !Number.isFinite(row.credit) || row.credit < 0 || row.credit > 2) return 'transcript.history.invalidSubject';
  const marks = [row.semester1, row.semester2, row.fullYear].filter((value): value is string => !!value);
  if (!marks.length || marks.some(mark => mark.length > 16 || historicalScore(mark, row.scale) == null) ||
    marks.some(mark => ['Pass', 'Fail'].includes(mark)) && marks.some(mark => !['Pass', 'Fail'].includes(mark)))
    return 'transcript.history.invalidMark';
  return null;
}

export function historicalYearError(year: TranscriptYearRecord): string | null {
  const rows = year.historicalSubjects || [];
  if ((rows.length || year.displayMode === 'narrative') && !['5', '6', '7', '8', '9', '10'].includes(year.gradeLevel || '') ||
    rows.length > 100 || new Set(rows.map(row => row.subjectCode.toLowerCase())).size !== rows.length ||
    year.schoolName && year.schoolName.length > 255 || year.studyNotes && year.studyNotes.length > 2000 ||
    year.ibCorePoints != null && (!Number.isInteger(year.ibCorePoints) || year.ibCorePoints < 0 || year.ibCorePoints > 3) ||
    year.ibPredictedTotal && !/^(?:[0-9]|[1-3][0-9]|4[0-5])[+-]?$/.test(year.ibPredictedTotal)) return 'transcript.history.invalidYear';
  if (year.sourceTranscriptUrl) {
    try { const url = new URL(year.sourceTranscriptUrl); if (url.protocol !== 'https:' || url.username || url.password || year.sourceTranscriptUrl.length > 2048) return 'transcript.history.invalidUrl'; }
    catch { return 'transcript.history.invalidUrl'; }
  }
  return rows.map(historicalRowError).find(error => error) || null;
}

/** Preview uses the same scale conversion and weighted GPA rules as the API projection. */
export function withHistoricalResults(grade: SchoolTranscriptGrade, year: TranscriptYearRecord): SchoolTranscriptGrade {
  if (!year.historicalSubjects?.length && !grade.subjects.some(row => row.isHistorical) && year.displayMode !== 'narrative') return grade;
  const subjects = grade.subjects.filter(row => !row.isHistorical).map(row => ({ ...row }));
  for (const row of year.historicalSubjects || []) {
    if (historicalRowError(row) || subjects.some(subject => subject.subjectCode.toLowerCase() === row.subjectCode.toLowerCase())) continue;
    const s1 = historicalScore(row.semester1, row.scale), s2 = historicalScore(row.semester2, row.scale);
    const passFail = [row.semester1, row.semester2, row.fullYear].some(mark => mark === 'Pass' || mark === 'Fail');
    const fullYear = historicalScore(row.fullYear, row.scale) ?? (s1 != null && s2 != null
      ? passFail ? s1 >= 50 && s2 >= 50 ? 100 : 0 : ['letter', 'gpa'].includes(row.scale) ? null : Math.round(((s1 + s2 * 2) / 3 + Number.EPSILON) * 10) / 10 : null);
    subjects.push({ subjectCode: row.subjectCode, subject: row.subjectName, englishName: row.subjectName,
      semester1Final: s1, semester2Final: s2, yearAverage: fullYear, credit: row.credit,
      isHistorical: true, isPassFail: passFail, historicalScale: row.scale, historicalSemester1: row.semester1,
      historicalSemester2: row.semester2, historicalFullYear: row.fullYear, courseNames: [], classScores: [] } as TranscriptSubject);
  }
  const visible = year.displayMode === 'narrative' ? [] : subjects;
  const eligible = visible.filter(subject => subject.credit > 0 && !subject.isPassFail && !isPassFail(subject.subjectCode, false));
  const gpa = (period: 'yearAverage' | 'semester1Final') => {
    const complete = eligible.filter(row => row[period] != null);
    const credits = complete.reduce((sum, row) => sum + row.credit, 0);
    return !credits || period === 'yearAverage' && complete.length !== eligible.length ? null :
      Math.round(complete.reduce((sum, row) => sum + Number(formatTranscriptScore(row[period], 'gpa')) * row.credit, 0) / credits * 100) / 100;
  };
  return { ...grade, subjects: visible, gpa: gpa('yearAverage'), semester1Gpa: gpa('semester1Final'),
    totalSubjects: visible.length, averageScore: visible.length && visible.every(row => row.yearAverage != null && !['letter', 'gpa'].includes(row.historicalScale || ''))
      ? visible.reduce((sum, row) => sum + row.yearAverage!, 0) / visible.length : null };
}
