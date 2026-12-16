import type { WorkspaceAiChartSnapshot } from './report-builder.service';

export interface StandardAiEvidence {
  charts: WorkspaceAiChartSnapshot[];
  filters?: ReadonlyArray<readonly [label: string, value: string | number | null | undefined]>;
  usesActivityPeriod?: boolean;
}

export interface StandardAiReportSource {
  aiReportEvidence(): StandardAiEvidence | null;
}

export type EvidenceColumn<Row> = readonly [
  name: string,
  value: (row: Row) => number | null | undefined,
  unit?: string,
];

export function reportEvidence<Row>(
  chartId: string,
  title: string,
  rows: readonly Row[],
  label: (row: Row) => string,
  columns: ReadonlyArray<EvidenceColumn<Row>>,
): WorkspaceAiChartSnapshot {
  const included = rows.slice(0, 100);
  return {
    chartId,
    title,
    chartType: 'table',
    source: included.length < rows.length ? `First ${included.length} of ${rows.length} rows` : 'Report summary',
    series: columns.map(([name, value, unit = '']) => ({
      name,
      unit,
      points: included.map(row => ({ label: label(row), value: value(row) ?? null })),
    })).filter(series => series.points.some(point => point.value !== null)),
  };
}

export function summaryEvidence(
  chartId: string,
  title: string,
  metrics: ReadonlyArray<readonly [label: string, value: number | null | undefined]>,
): WorkspaceAiChartSnapshot {
  return reportEvidence(chartId, title, metrics, ([label]) => label, [[title, ([, value]) => value]]);
}
