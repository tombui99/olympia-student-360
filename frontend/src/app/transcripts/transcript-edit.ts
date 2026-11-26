import type { CanDeactivateFn } from '@angular/router';
import { ibSubjects, subjectName, TRANSCRIPT_PERIODS } from './transcript-display';
import type { SchoolTranscript, TranscriptBilingualRecord, TranscriptRecord } from './transcripts.service';
import { historicalYearError } from './transcript-historical';

function hasBilingualResults(bilingual?: TranscriptBilingualRecord | null): boolean {
  return !!bilingual && Object.values(bilingual).some(row => TRANSCRIPT_PERIODS.some(period => !!row[period]?.trim()));
}

export function hasTranscriptCustomizations(record?: TranscriptRecord): boolean {
  if (!record) return false;
  return [record.transcriptName, record.enrollmentDate, record.graduationDate,
    record.graduationExamDate, record.ibReleaseDate, record.notes, record.enrollmentSummary, record.secondarySummary].some(value => !!value?.trim()) ||
    record.ibCorePoints != null || record.years.some(year => !!year.gradeLevel || year.showAverage != null ||
      hasBilingualResults(year.bilingual) || year.ibSubjects.length > 0 || !!year.historicalSubjects?.length || !!year.schoolName || !!year.studyNotes ||
      !!year.sourceTranscriptUrl || year.displayMode === 'narrative' || year.ibCorePoints != null || !!year.ibPredictedTotal || year.credits.some(row => row.credit !== 1 ||
        !!row.englishName?.trim() || !!row.vietnameseName?.trim()));
}

export function createTranscriptDraft(source: SchoolTranscript): TranscriptRecord {
  const draft = structuredClone(source.record || { revision: 0, years: [] });
  const years = new Set([...source.years.map(year => year.academicYear),
    ...(source.academicYearOptions || []), ...draft.years.map(year => year.academicYear)]);
  for (const academicYear of years) {
    let entry = draft.years.find(year => year.academicYear === academicYear);
    if (!entry) {
      entry = { academicYear, gradeLevel: null, showAverage: null, credits: [], ibSubjects: [] };
      draft.years.push(entry);
    }
    if (!entry.bilingual) {
      const emptyResults = () => ({ semester1: null, semester2: null, fullYear: null });
      entry.bilingual = { experientialActivities: emptyResults(), localEducation: emptyResults(),
        conduct: emptyResults(), academic: emptyResults() };
    }
    for (const subject of source.years.find(year => year.academicYear === academicYear)?.grades.flatMap(grade => grade.subjects) || []) {
      if (!entry.credits.some(credit => credit.subjectCode === subject.subjectCode))
        entry.credits.push({ subjectCode: subject.subjectCode, credit: subject.credit });
    }
    // These are editable placeholders, never a conversion from Canvas scores to IB marks.
    entry.ibSubjects = ibSubjects(source, academicYear).map(row => structuredClone(row));
  }
  draft.years.sort((a, b) => a.academicYear.localeCompare(b.academicYear));
  return draft;
}

export function prepareTranscriptRecord(draft: TranscriptRecord, source: SchoolTranscript): TranscriptRecord {
  const payload = structuredClone(draft);
  for (const key of ['enrollmentDate', 'graduationDate', 'graduationExamDate', 'ibReleaseDate'] as const)
    payload[key] ||= null;
  payload.ibCorePoints ??= null;
  for (const year of payload.years) {
    if (year.bilingual) {
      for (const results of Object.values(year.bilingual))
        for (const period of TRANSCRIPT_PERIODS) results[period] = results[period]?.trim() || null;
      if (!hasBilingualResults(year.bilingual)) delete year.bilingual;
    }
    const subjects = source.years.find(row => row.academicYear === year.academicYear)?.grades.flatMap(grade => grade.subjects) || [];
    year.ibSubjects = year.ibSubjects.filter(row => {
      const original = subjects.find(subject => subject.subjectCode === row.subjectCode);
      return !original || row.subjectCode.startsWith('manual-') ||
        [row.level, row.predictedGrade, row.term1, row.term2, row.term3, row.term4].some(value => value?.trim()) ||
        row.subjectName.trim() !== subjectName(original);
    });
    if (year.ibSubjects.length && !year.gradeLevel)
      year.gradeLevel = source.years.find(row => row.academicYear === year.academicYear)?.grades[0]?.gradeLevel || null;
  }
  return payload;
}

export function transcriptRecordError(record: TranscriptRecord): string | null {
  const historicalError = record.years.map(historicalYearError).find(error => error);
  if (historicalError) return historicalError;
  if ((record.enrollmentSummary?.length || 0) > 2000 || (record.secondarySummary?.length || 0) > 2000) return 'transcript.editor.error';
  if (record.years.some(year => year.ibSubjects.length && !['11', '12'].includes(year.gradeLevel || '')))
    return 'transcript.editor.gradeRequired';
  if (record.enrollmentDate && record.graduationDate && record.enrollmentDate > record.graduationDate ||
      record.ibCorePoints != null && (!Number.isInteger(record.ibCorePoints) || record.ibCorePoints < 0 || record.ibCorePoints > 3) ||
      record.years.some(year => year.credits.some(row => typeof row.credit !== 'number' || !Number.isFinite(row.credit) || row.credit < 0 || row.credit > 2) ||
        year.ibSubjects.some(row => !row.subjectName.trim() ||
          !!row.predictedGrade && !/^(?:[1-7][+-]?|[A-E]|Pass|Fail)$/.test(row.predictedGrade) ||
          [row.term1, row.term2, row.term3, row.term4]
            .some(mark => !!mark?.trim() && !/^(?:[1-6](?:\.5)?|7|[A-E]|Pass|Fail)$/.test(mark)))))
    return 'transcript.editor.error';
  return null;
}

export const transcriptEditGuard: CanDeactivateFn<{ canLeaveTranscript(): boolean }> =
  component => component.canLeaveTranscript();
