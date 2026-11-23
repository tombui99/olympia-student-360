import { Workbook, type CellValue } from 'exceljs';
import { ibSubjects } from './transcript-display';
import type { SchoolTranscript, TranscriptIbSubject, TranscriptRecord } from './transcripts.service';

export const IB_EXCEL_MAX_BYTES = 2 * 1024 * 1024;
export const IB_EXCEL_HEADERS = ['Academic year', 'Grade', 'Subject code', 'Subject name', 'HL/SL',
  'Predicted grade', 'Term 1', 'Term 2', 'Term 3', 'Term 4'] as const;
const fields = ['predictedGrade', 'term1', 'term2', 'term3', 'term4'] as const;
const sheetName = 'IB Subjects';
const format = 'Olympia IB transcript v1';
const maxRows = 600;
export type ExcelTranslator = (key: string) => string;
export interface IbImportIssue { cell: string; key: string; }
export interface IbImportRow extends TranscriptIbSubject { row: number; academicYear: string; gradeLevel: string; }
export interface IbImportPreview { rows: IbImportRow[]; issues: IbImportIssue[]; record: TranscriptRecord | null; }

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
        formulae: [col === 2 ? '"11,12"' : col === 5 ? '"HL,SL"' : '"1,2,3,4,5,6,7,A,B,C,D,E,Pass,Fail"'],
      };
    }
  }
  sheet.autoFilter = 'A1:J601';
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
  ]);
  guide.eachRow(row => {
    row.height = 40;
    row.eachCell(cell => { cell.font = { name: 'Arial', size: 11 }; cell.alignment = { vertical: 'middle', wrapText: true }; });
    row.getCell(1).font = { name: 'Arial', size: 11, bold: true, color: { argb: 'FF32124F' } };
  });
  return workbook;
}

export function validateIbWorkbook(workbook: Workbook, source: SchoolTranscript): IbImportPreview {
  const issues: IbImportIssue[] = [], rows: IbImportRow[] = [];
  const add = (cell: string, key: string) => issues.push({ cell, key: `transcript.import.${key}` });
  const sheet = workbook.getWorksheet(sheetName), guide = workbook.getWorksheet('Instructions');
  if (!sheet || !guide || workbook.worksheets.length !== 2) {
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
    check(5, !level || ['HL', 'SL'].includes(level), 'level');
    marks.forEach((mark, col) => check(col + 6, !mark || /^(?:[1-7]|[A-E]|Pass|Fail)$/.test(mark), 'mark'));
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
  if (!rows.length && !issues.length) add('', 'empty');
  if (record.years.length > 20 || record.years.some(year => year.ibSubjects.length > 30)) add('', 'limits');
  if (new TextEncoder().encode(JSON.stringify(record)).byteLength > 256_000) add('', 'payloadSize');
  record.years.sort((a, b) => a.academicYear.localeCompare(b.academicYear));
  return { rows, issues, record: issues.length ? null : record };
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
    if (expanded > 20 * 1024 * 1024) return false;
    offset += 46 + view.getUint16(offset + 28, true) + view.getUint16(offset + 30, true) + view.getUint16(offset + 32, true);
  }
  return offset === end;
}

export async function readIbExcel(buffer: ArrayBuffer, source: SchoolTranscript): Promise<IbImportPreview> {
  if (!isBoundedXlsx(buffer)) throw new Error('transcript.import.fileError');
  const workbook = new Workbook();
  await workbook.xlsx.load(buffer);
  return validateIbWorkbook(workbook, source);
}
