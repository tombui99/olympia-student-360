import { Workbook, type CellValue, type Worksheet } from 'exceljs';
import { ibSubjects, internationalStudentName } from './transcript-display';
import { HISTORICAL_SCALES, historicalRowError, historicalYearError } from './transcript-historical';
import type { SchoolTranscript, TranscriptHistoricalSubject, TranscriptIbSubject, TranscriptRecord, TranscriptYearRecord } from './transcripts.service';

export const IB_EXCEL_MAX_BYTES = 10 * 1024 * 1024;
export const IB_EXCEL_HEADERS = ['Academic year', 'Grade', 'Subject code', 'Subject name', 'HL/SL',
  'Predicted grade', 'Term 1', 'Term 2', 'Term 3', 'Term 4'] as const;
const fields = ['predictedGrade', 'term1', 'term2', 'term3', 'term4'] as const;
const sheetName = 'IB Subjects';
const format = 'Olympia IB transcript v1';
const maxRows = 600;
export const HISTORICAL_HEADERS = ['Academic year', 'Grade', 'Subject code', 'Subject name', 'Score scale', 'S1F', 'S2F', 'YR', 'Credit', 'School'] as const;
export const STUDY_HEADERS = ['Academic year', 'Grade', 'School', 'Display mode', 'Study notes', 'Original transcript URL', 'IB core points', 'Predicted total'] as const;
export type ExcelTranslator = (key: string) => string;
export interface IbImportIssue { cell: string; key: string; }
export interface IbImportRow extends TranscriptIbSubject { row: number; academicYear: string; gradeLevel: string; }
export interface HistoricalImportRow extends TranscriptHistoricalSubject { row: number; academicYear: string; gradeLevel: string; schoolName?: string; }
export interface IbImportPreview { rows: IbImportRow[]; historicalRows?: HistoricalImportRow[]; studyRows?: TranscriptYearRecord[]; issues: IbImportIssue[]; record: TranscriptRecord | null; }

/** Keep template generation in this lazy-loaded module, alongside the parser's schema. */
export function createIbTemplate(source: SchoolTranscript, t: ExcelTranslator): Workbook {
  const workbook = new Workbook();
  workbook.creator = 'Olympia Student 360';
  const sheet = workbook.addWorksheet(sheetName, { views: [{ state: 'frozen', ySplit: 1, xSplit: 4, showGridLines: false }] });
  sheet.columns = IB_EXCEL_HEADERS.map((header, index) => ({ header, width: [19, 12, 28, 48][index] || 19 }));
  sheet.getRow(1).height = 30;
  sheet.getRow(1).eachCell(cell => {
    cell.font = { name: 'Arial', size: 11, bold: true, color: { argb: 'FFFFFFFF' } };
    cell.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FF32124F' } };
    cell.alignment = { horizontal: 'center', vertical: 'middle' };
  });
  const years = new Set([...source.years.map(year => year.academicYear), ...(source.record?.years || []).map(year => year.academicYear)]);
  for (const academicYear of [...years].sort()) {
    const savedGrade = source.record?.years.find(year => year.academicYear === academicYear)?.gradeLevel;
    const grade = savedGrade || source.years.find(year => year.academicYear === academicYear)?.grades.find(row => ['11', '12'].includes(row.gradeLevel))?.gradeLevel;
    if (!grade || !['11', '12'].includes(grade)) continue;
    for (const subject of ibSubjects(source, academicYear))
      sheet.addRow([academicYear, Number(grade), subject.subjectCode, subject.subjectName, subject.level || null,
        ...fields.map(field => /^[1-7]$/.test(subject[field] || '') ? Number(subject[field]) : subject[field] || null)]);
  }
  // Reserve a bounded input area with native Excel dropdowns. Imports validate again independently.
  for (let index = 2; index <= maxRows + 1; index++) {
    const row = sheet.getRow(index);
    row.height = Math.max(23, Math.ceil(String(row.getCell(4).value || '').length / 45) * 16);
    for (let col = 1; col <= IB_EXCEL_HEADERS.length; col++) {
      const cell = row.getCell(col);
      cell.font = { name: 'Arial', size: 11 };
      cell.alignment = { vertical: 'middle', horizontal: col === 2 || col >= 6 ? 'right' : 'left', wrapText: col === 4 };
      cell.numFmt = col === 2 ? '0' : col >= 6 ? 'General' : '@';
      cell.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FFFFF8E7' } };
      if (col === 2 || col >= 5) cell.dataValidation = {
        type: 'list', allowBlank: true, showErrorMessage: true, errorStyle: 'stop',
        errorTitle: t('transcript.import.invalidValue'), error: t(col === 2 ? 'transcript.import.grade' : col === 5 ? 'transcript.import.level' : 'transcript.import.mark'),
        formulae: [col === 2 ? '"11,12"' : col === 5 ? '"HL,SL,CORE"' : col === 6 ?
          '"1,1+,1-,2,2+,2-,3,3+,3-,4,4+,4-,5,5+,5-,6,6+,6-,7,7+,7-,A,B,C,D,E,Pass,Fail"' :
          '"1,1.5,2,2.5,3,3.5,4,4.5,5,5.5,6,6.5,7,A,B,C,D,E,Pass,Fail"'],
      };
    }
  }
  sheet.autoFilter = 'A1:J601';
  const history = addInputSheet(workbook, 'Previous Results', HISTORICAL_HEADERS);
  const studies = addInputSheet(workbook, 'Study History', STUDY_HEADERS);
  for (const year of source.record?.years || []) {
    for (const row of year.historicalSubjects || []) history.addRow([year.academicYear, Number(year.gradeLevel), row.subjectCode,
      row.subjectName, row.scale, row.semester1 || null, row.semester2 || null, row.fullYear || null, row.credit, year.schoolName || null]);
    if (year.schoolName || year.studyNotes || year.sourceTranscriptUrl || year.displayMode === 'narrative' || year.ibCorePoints != null || year.ibPredictedTotal)
      studies.addRow([year.academicYear, Number(year.gradeLevel), year.schoolName || null, year.displayMode || 'grades', year.studyNotes || null,
        year.sourceTranscriptUrl || null, year.ibCorePoints ?? null, year.ibPredictedTotal || null]);
  }
  for (let row = 2; row <= maxRows + 1; row++) {
    history.getCell(row, 2).dataValidation = { type: 'list', allowBlank: true, formulae: ['"5,6,7,8,9,10"'] };
    history.getCell(row, 5).dataValidation = { type: 'list', allowBlank: true, formulae: ['"ten-point,percentage,letter,gpa"'] };
    history.getCell(row, 9).dataValidation = { type: 'decimal', operator: 'between', allowBlank: true, formulae: [0, 2] };
    studies.getCell(row, 4).dataValidation = { type: 'list', allowBlank: true, formulae: ['"grades,narrative"'] };
    studies.getCell(row, 7).dataValidation = { type: 'whole', operator: 'between', allowBlank: true, formulae: [0, 3] };
  }
  const guide = workbook.addWorksheet('Instructions', { views: [{ showGridLines: false }] });
  guide.getColumn(1).width = 28;
  guide.getColumn(2).width = 110;
  guide.addRows([
    ['Template', format], ['Student ID', source.studentProfileId], ['SIS user ID', source.sisUserId || ''],
    ['Revision', source.record?.revision || 0], ['Student', source.studentName || ''], [],
    [t('transcript.import.instructions'), t('transcript.import.templateHelp')],
    ['Academic year', t('transcript.import.year')], ['Grade', t('transcript.import.grade')],
    ['Subject code', t('transcript.import.code')], ['Subject name', t('transcript.import.name')],
    ['HL/SL', t('transcript.import.level')], ['Predicted grade / Term 1–4', t('transcript.import.mark')],
    [t('transcript.import.updateLabel'), t('transcript.import.updateHelp')],
    [t('transcript.import.blankLabel'), t('transcript.import.blankHelp')],
    [t('transcript.import.example'), '2026-2027, 11, manual-biology, Biology, HL, 6, 6, 7, 6, 7'],
    ['Previous Results', t('transcript.history.excelHelp')],
    ['Study History', t('transcript.history.studyHelp')],
  ]);
  guide.eachRow(row => {
    row.height = Math.max(30, Math.ceil(String(row.getCell(2).value ?? '').length / 100) * 16 + 8);
    row.eachCell(cell => { cell.font = { name: 'Arial', size: 11 }; cell.alignment = { vertical: 'middle', wrapText: true }; });
    row.getCell(1).font = { name: 'Arial', size: 11, bold: true, color: { argb: 'FF32124F' } };
  });
  return workbook;
}

export function validateIbWorkbook(workbook: Workbook, source: SchoolTranscript): IbImportPreview {
  const issues: IbImportIssue[] = [], rows: IbImportRow[] = [];
  const add = (cell: string, key: string) => issues.push({ cell, key: `transcript.import.${key}` });
  const sheet = workbook.getWorksheet(sheetName), guide = workbook.getWorksheet('Instructions');
  if (!sheet || !guide || workbook.worksheets.some(sheet => !['IB Subjects', 'Instructions', 'Previous Results', 'Study History'].includes(sheet.name))) {
    add('', 'structure'); return { rows, issues, record: null };
  }
  if (guide.getCell('A1').value !== 'Template' || guide.getCell('B1').value !== format) add('Instructions!B1', 'structure');
  if (guide.getCell('B2').value !== source.studentProfileId || guide.getCell('B3').value !== (source.sisUserId || '')) add('Instructions!B2:B3', 'studentMismatch');
  if (guide.getCell('B4').value !== (source.record?.revision || 0)) add('Instructions!B4', 'stale');
  if (sheet.rowCount > maxRows + 1 || sheet.columnCount > IB_EXCEL_HEADERS.length) add(sheetName, 'limits');
  IB_EXCEL_HEADERS.forEach((header, index) => {
    if (sheet.getCell(1, index + 1).value !== header) add(sheet.getCell(1, index + 1).address, 'headers');
  });
  if (issues.length) return { rows, issues, record: null };
  const seen = new Set<string>(), grades = new Map<string, string>();
  const record: TranscriptRecord = structuredClone(source.record || { revision: 0, years: [] });
  for (let index = 2; index <= sheet.rowCount; index++) {
    const excelRow = sheet.getRow(index);
    const before = issues.length;
    const values = IB_EXCEL_HEADERS.map((_, col) => {
      const cell = excelRow.getCell(col + 1);
      if (cell.isMerged || !isPlainValue(cell.value)) { add(cell.address, 'literal'); return ''; }
      return String(cell.value ?? '').trim();
    });
    if (values.every(value => !value)) continue;
    const [academicYear, gradeLevel, subjectCode, subjectName, level, ...marks] = values;
    const check = (col: number, valid: boolean, key: string) => { if (!valid) add(excelRow.getCell(col).address, key); };
    check(1, /^20\d{2}-20\d{2}$/.test(academicYear) && Number(academicYear.slice(5)) === Number(academicYear.slice(0, 4)) + 1, 'year');
    check(2, ['11', '12'].includes(gradeLevel), 'grade');
    check(3, /^[a-zA-Z0-9][a-zA-Z0-9_-]{0,99}$/.test(subjectCode), 'code');
    check(4, subjectName.length > 0 && subjectName.length <= 255 && !/[\u0000-\u001f\u007f]/.test(subjectName), 'name');
    check(5, !level || ['HL', 'SL', 'CORE'].includes(level), 'level');
    marks.forEach((mark, col) => check(col + 6, !mark || (col === 0 ? /^(?:[1-7][+-]?|[A-E]|Pass|Fail)$/ : /^(?:[1-6](?:\.5)?|7|[A-E]|Pass|Fail)$/).test(mark), 'mark'));
    const key = `${academicYear}:${subjectCode.toLowerCase()}`;
    check(3, !seen.has(key), 'duplicate'); seen.add(key);
    check(2, !grades.has(academicYear) || grades.get(academicYear) === gradeLevel, 'gradeConflict'); grades.set(academicYear, gradeLevel);
    const savedYear = record.years.find(year => year.academicYear === academicYear);
    const existingGrades = savedYear?.gradeLevel ? [savedYear.gradeLevel] :
      source.years.find(year => year.academicYear === academicYear)?.grades.map(grade => grade.gradeLevel) || [];
    check(2, existingGrades.every(grade => grade === gradeLevel), 'gradeConflict');
    // Unfilled placeholders from a fresh template do not create empty transcript records.
    if (!level && marks.every(mark => !mark)) continue;
    check(6, marks.some(mark => !!mark), 'marksRequired');
    if (issues.length !== before) continue;
    const subject: TranscriptIbSubject = { subjectCode, subjectName, level: level || null };
    fields.forEach((field, col) => subject[field] = marks[col] || null);
    rows.push({ ...subject, row: index, academicYear, gradeLevel });
    let year = savedYear;
    if (!year) { year = { academicYear, gradeLevel, credits: [], ibSubjects: [] }; record.years.push(year); }
    year.gradeLevel = gradeLevel;
    const existing = year.ibSubjects.findIndex(row => row.subjectCode.toLowerCase() === subjectCode.toLowerCase());
    if (existing >= 0) {
      // Retain the authoritative code's casing for existing subject references.
      subject.subjectCode = year.ibSubjects[existing].subjectCode;
      year.ibSubjects[existing] = subject;
    } else year.ibSubjects.push(subject);
  }
  const historicalRows: HistoricalImportRow[] = [], studyRows: TranscriptYearRecord[] = [];
  validateHistoricalSheets(workbook, source, record, historicalRows, studyRows, issues);
  if (!rows.length && !historicalRows.length && !studyRows.length && !issues.length) add('', 'empty');
  if (record.years.length > 20 || record.years.some(year => year.ibSubjects.length > 30)) add('', 'limits');
  if (new TextEncoder().encode(JSON.stringify(record)).byteLength > 256_000) add('', 'payloadSize');
  record.years.sort((a, b) => a.academicYear.localeCompare(b.academicYear));
  return { rows, historicalRows, studyRows, issues, record: issues.length ? null : record };
}

function isPlainValue(value: CellValue): boolean {
  return value == null || typeof value === 'string' || typeof value === 'number' && Number.isFinite(value);
}

/** Inspect ZIP sizes before ExcelJS expands the file, including highly compressed workbooks. */
export function isBoundedXlsx(buffer: ArrayBuffer): boolean {
  if (buffer.byteLength < 22 || buffer.byteLength > IB_EXCEL_MAX_BYTES) return false;
  const view = new DataView(buffer);
  if (view.getUint32(0, true) !== 0x04034b50) return false;
  let end = buffer.byteLength - 22;
  for (; end >= Math.max(0, buffer.byteLength - 65557); end--) if (view.getUint32(end, true) === 0x06054b50) break;
  if (end < 0 || end < buffer.byteLength - 65557) return false;
  const count = view.getUint16(end + 10, true), size = view.getUint32(end + 12, true);
  let offset = view.getUint32(end + 16, true), expanded = 0;
  if (!count || count > 1000 || offset + size !== end || view.getUint16(end + 4, true) || view.getUint16(end + 6, true)) return false;
  for (let entry = 0; entry < count; entry++) {
    if (offset + 46 > end || view.getUint32(offset, true) !== 0x02014b50 || view.getUint16(offset + 8, true) & 1) return false;
    expanded += view.getUint32(offset + 24, true);
    if (expanded > 50 * 1024 * 1024) return false;
    offset += 46 + view.getUint16(offset + 28, true) + view.getUint16(offset + 30, true) + view.getUint16(offset + 32, true);
  }
  return offset === end;
}

export async function readIbExcel(buffer: ArrayBuffer, source: SchoolTranscript, options?: { year1: string }): Promise<IbImportPreview> {
  if (!isBoundedXlsx(buffer)) throw new Error('transcript.import.fileError');
  const workbook = new Workbook();
  await workbook.xlsx.load(buffer);
  return workbook.getWorksheet('IB Subjects') ? validateIbWorkbook(workbook, source) : readSchoolIbWorkbook(workbook, source, options?.year1 || '');
}

function addInputSheet(workbook: Workbook, name: string, headers: readonly string[]) {
  const sheet = workbook.addWorksheet(name, { views: [{ state: 'frozen', ySplit: 1, showGridLines: false }] });
  sheet.columns = headers.map((header, col) => ({ header, width: col === 0 ? 18 : col === 1 ? 10 : col === 3 || col === 4 ? 36 : 24 }));
  sheet.getRow(1).height = 32;
  sheet.getRow(1).eachCell(cell => {
    cell.font = { name: 'Arial', size: 11, bold: true, color: { argb: 'FFFFFFFF' } };
    cell.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FF32124F' } };
    cell.alignment = { wrapText: true, vertical: 'middle' };
  });
  sheet.autoFilter = { from: 'A1', to: `${String.fromCharCode(64 + headers.length)}601` };
  return sheet;
}

function validateHistoricalSheets(workbook: Workbook, source: SchoolTranscript, record: TranscriptRecord,
  rows: HistoricalImportRow[], studies: TranscriptYearRecord[], issues: IbImportIssue[]): void {
  const yearEntry = (academicYear: string, gradeLevel: string) => {
    let year = record.years.find(year => year.academicYear === academicYear);
    if (!year) { year = { academicYear, gradeLevel, credits: [], ibSubjects: [] }; record.years.push(year); }
    return year;
  };
  for (const [name, headers] of [['Previous Results', HISTORICAL_HEADERS], ['Study History', STUDY_HEADERS]] as const) {
    const sheet = workbook.getWorksheet(name); if (!sheet) continue;
    const add = (cell: string, key: string) => issues.push({ cell: `${name}!${cell}`, key });
    if (sheet.rowCount > 601 || sheet.columnCount > headers.length) { add('', 'transcript.import.limits'); continue; }
    if (headers.some((header, col) => sheet.getCell(1, col + 1).value !== header)) { add('1', 'transcript.import.headers'); continue; }
    const seen = new Set<string>(), schools = new Map<string, string>();
    for (let index = 2; index <= sheet.rowCount; index++) {
      const before = issues.length;
      const cells = headers.map((_, col) => {
        const cell = sheet.getCell(index, col + 1), value = cell.value;
        if (name === 'Study History' && col === 5 && value && typeof value === 'object' && 'hyperlink' in value) return value.hyperlink;
        if (cell.isMerged || !isPlainValue(value)) { add(cell.address, 'transcript.import.literal'); return ''; }
        return String(value ?? '').trim();
      });
      if (cells.every(value => !value)) continue;
      const [academicYear, gradeLevel] = cells;
      if (!/^20\d{2}-20\d{2}$/.test(academicYear) || Number(academicYear.slice(5)) !== Number(academicYear.slice(0, 4)) + 1) add(`A${index}`, 'transcript.import.year');
      if (!(name === 'Previous Results' ? ['5', '6', '7', '8', '9', '10'] : ['5', '6', '7', '8', '9', '10', '11', '12']).includes(gradeLevel)) add(`B${index}`, 'transcript.history.invalidYear');
      const existing = record.years.find(year => year.academicYear === academicYear);
      const sourceGrades = existing?.gradeLevel ? [existing.gradeLevel] : source.years.find(year => year.academicYear === academicYear)?.grades.map(grade => grade.gradeLevel) || [];
      if (sourceGrades.some(grade => grade !== gradeLevel)) add(`B${index}`, 'transcript.import.gradeConflict');
      if (name === 'Previous Results') {
        const [, , subjectCode, subjectName, scale, semester1, semester2, fullYear, credit, schoolName] = cells;
        const row: TranscriptHistoricalSubject = { subjectCode, subjectName, scale: scale as TranscriptHistoricalSubject['scale'],
          semester1: semester1 || null, semester2: semester2 || null, fullYear: fullYear || null, credit: credit === '' ? 1 : Number(credit) };
        const rowError = historicalRowError(row); if (rowError) add(`C${index}:I${index}`, rowError);
        if (schoolName && schools.has(academicYear) && schools.get(academicYear) !== schoolName) add(`J${index}`, 'transcript.history.schoolConflict');
        if (schoolName) schools.set(academicYear, schoolName);
        const key = `${academicYear}:${subjectCode.toLowerCase()}`;
        if (seen.has(key)) add(`C${index}`, 'transcript.import.duplicate'); seen.add(key);
        if (source.years.find(year => year.academicYear === academicYear)?.grades.some(grade => grade.subjects.some(subject =>
          !subject.isHistorical && subject.subjectCode.toLowerCase() === subjectCode.toLowerCase()))) add(`C${index}`, 'transcript.history.canvasConflict');
        if (issues.length !== before) continue;
        const year = yearEntry(academicYear, gradeLevel); year.historicalSubjects ||= [];
        const existingRow = year.historicalSubjects.findIndex(subject => subject.subjectCode.toLowerCase() === subjectCode.toLowerCase());
        if (existingRow >= 0) year.historicalSubjects[existingRow] = row; else year.historicalSubjects.push(row);
        if (schoolName) year.schoolName = schoolName;
        rows.push({ ...row, row: index, academicYear, gradeLevel, schoolName });
      } else {
        if (seen.has(academicYear)) add(`A${index}`, 'transcript.import.duplicate'); seen.add(academicYear);
        const [, , schoolName, displayMode, studyNotes, sourceTranscriptUrl, ibCorePoints, ibPredictedTotal] = cells;
        const year: TranscriptYearRecord = { ...(existing || { academicYear, gradeLevel, credits: [], ibSubjects: [] }),
          gradeLevel, schoolName: schoolName || null, displayMode: (displayMode || 'grades') as 'grades' | 'narrative', studyNotes: studyNotes || null,
          sourceTranscriptUrl: sourceTranscriptUrl || null, ibCorePoints: ibCorePoints === '' ? null : Number(ibCorePoints), ibPredictedTotal: ibPredictedTotal || null };
        if (!['grades', 'narrative'].includes(displayMode || 'grades')) add(`D${index}`, 'transcript.history.invalidYear');
        const error = historicalYearError(year); if (error) add(`C${index}:H${index}`, error);
        if (issues.length !== before) continue;
        Object.assign(yearEntry(academicYear, gradeLevel), year); studies.push(year);
      }
    }
  }
  for (const year of record.years) {
    const error = historicalYearError(year); if (error) issues.push({ cell: year.academicYear, key: error });
  }
}

/** The school's wide workbook has paired level/result rows and one column group per IB term. */
export function readSchoolIbWorkbook(workbook: Workbook, source: SchoolTranscript, year1: string): IbImportPreview {
  const invalid = (key: string, cell = ''): IbImportPreview => ({ rows: [], issues: [{ cell, key: `transcript.import.${key}` }], record: null });
  if (!/^20\d{2}-20\d{2}$/.test(year1) || Number(year1.slice(5)) !== Number(year1.slice(0, 4)) + 1) return invalid('schoolYearRequired');
  const year2 = `${Number(year1.slice(0, 4)) + 1}-${Number(year1.slice(0, 4)) + 2}`;
  let candidate: { sheet: Worksheet; header: number } | undefined;
  for (const sheet of workbook.worksheets) {
    if (sheet.columnCount > 250 || sheet.rowCount > 5000) continue;
    for (let header = 2; header <= Math.min(100, sheet.rowCount); header++) {
      const values = Array.from({ length: sheet.columnCount }, (_, col) => schoolCellText(sheet, header, col + 1).trim());
      if (['CAS', 'TOK', 'EE'].every(value => values.includes(value)) &&
          values.some((_, col) => /PREDICTED|DỰ ĐOÁN/i.test(schoolCellText(sheet, header - 1, col + 1)))) {
        if (candidate) return invalid('schoolAmbiguous');
        candidate = { sheet, header }; break;
      }
    }
  }
  if (!candidate) return invalid('schoolFormat');
  const { sheet, header } = candidate;
  const normalizeName = (value: string) => value.normalize('NFC').trim().replace(/\s+/g, ' ').toLocaleLowerCase();
  const names = new Set([source.studentName || '', source.transcriptName || '', internationalStudentName(source)].filter(Boolean).map(normalizeName));
  const matches: number[] = [];
  for (let row = header + 1; row < sheet.rowCount; row++) {
    const match = Array.from({ length: 5 }, (_, col) => schoolCellText(sheet, row, col + 1)).some(value => names.has(normalizeName(value)));
    const hasLevels = Array.from({ length: sheet.columnCount }, (_, col) => schoolCellText(sheet, row, col + 1).trim()).some(value => ['HL', 'SL', 'CORE'].includes(value));
    if (match && hasLevels) matches.push(row);
  }
  if (matches.length !== 1) return invalid(matches.length ? 'schoolAmbiguous' : 'schoolStudentMissing');
  const levelRow = matches[0], resultRow = levelRow + 1;
  const normalized = new Workbook(), data = normalized.addWorksheet('IB Subjects');
  data.addRow([...IB_EXCEL_HEADERS]);
  const guide = normalized.addWorksheet('Instructions');
  guide.addRows([['Template', format], ['Student ID', source.studentProfileId], ['SIS user ID', source.sisUserId || ''], ['Revision', source.record?.revision || 0]]);
  const studies = normalized.addWorksheet('Study History'); studies.addRow([...STUDY_HEADERS]);
  const imported = new Map<string, { values: CellValue[]; locations: string[] }>();
  let core: CellValue = null, total: CellValue = null;
  const scalar = (value: CellValue, aggregate = false): CellValue => {
    if (aggregate && value && typeof value === 'object' && 'result' in value) value = value.result ?? null;
    if (typeof value !== 'string') return value;
    const text = value.trim();
    const match = /^(\d+(?:\.\d+)?)([+-]?)$/.exec(text);
    return match ? match[2] ? `${Number(match[1])}${match[2]}` : Number(match[1]) : text;
  };
  for (let col = 1; col <= sheet.columnCount; col++) {
    const group = schoolCellText(sheet, header - 1, col).replace(/\s+/g, ' ').trim();
    const predicted = /PREDICTED|DỰ ĐOÁN/i.test(group);
    const term = /TERM\s*([1-4])\s*-\s*YEAR\s*([12])/i.exec(group);
    const name = schoolCellText(sheet, header, col).replace(/\u200b/g, '').trim();
    if (/^Total\s*\(?\/?45\)?$/i.test(name.replace(/\s+/g, ' '))) { total = scalar(sheet.getCell(resultRow, col).value, true); continue; }
    if (!predicted && !term) continue;
    const value = scalar(sheet.getCell(resultRow, col).value);
    if (predicted && /^CORE SCORE$/i.test(name)) { core = scalar(sheet.getCell(resultRow, col).value, true); continue; }
    if (!name || /^(?:Core Total|Total|DP Score|HL Score|Notes|Meeting graduation)/i.test(name.replace(/\s+/g, ' ')) || value == null || value === '') continue;
    const coreSubject = ['CAS', 'TOK', 'EE'].includes(name.toUpperCase());
    const level = coreSubject ? 'CORE' : schoolCellText(sheet, levelRow, col).trim();
    const academicYear = predicted || term![2] === '2' ? year2 : year1;
    const code = coreSubject ? name.toLowerCase() : `school-${name.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/-+$/g, '')}`.slice(0, 100);
    const key = `${academicYear}:${code}`;
    let entry = imported.get(key);
    if (!entry) {
      entry = { values: [academicYear, academicYear === year1 ? 11 : 12, code, name, level || null, null, null, null, null, null],
        locations: Array(10).fill(`${sheet.name}!${sheet.getCell(resultRow, col).address}`) };
      imported.set(key, entry);
    }
    if (entry.values[4] && level && entry.values[4] !== level) return invalid('schoolLevelConflict', `${sheet.name}!${sheet.getCell(levelRow, col).address}`);
    const target = predicted ? 5 : 5 + Number(term![1]);
    if (entry.values[target] != null) return invalid('duplicate', `${sheet.name}!${sheet.getCell(resultRow, col).address}`);
    entry.values[target] = value;
    entry.locations[target] = `${sheet.name}!${sheet.getCell(resultRow, col).address}`;
  }
  const entries = [...imported.values()]; entries.forEach(entry => data.addRow(entry.values));
  if (core != null || total != null) studies.addRow([year2, 12, null, 'grades', null, null, core, total == null ? null : String(total)]);
  const preview = validateIbWorkbook(normalized, source);
  preview.issues = preview.issues.map(issue => {
    const address = /^([A-J])(\d+)$/.exec(issue.cell);
    return address && entries[Number(address[2]) - 2] ? { ...issue, cell: entries[Number(address[2]) - 2].locations[address[1].charCodeAt(0) - 65] } : issue;
  });
  preview.rows = preview.rows.map(row => ({ ...row, row: resultRow }));
  return preview;
}

function schoolCellText(sheet: Worksheet, row: number, col: number): string {
  // ExcelJS .text throws for some merged cells with an empty master in Google Sheets exports.
  const value = sheet.getCell(row, col).value;
  if (value == null) return '';
  if (typeof value === 'string' || typeof value === 'number') return String(value);
  if (typeof value === 'object' && 'richText' in value) return value.richText.map(run => run.text).join('');
  if (typeof value === 'object' && 'text' in value) return String(value.text ?? '');
  if (typeof value === 'object' && 'result' in value && ['string', 'number'].includes(typeof value.result)) return String(value.result);
  return '';
}
