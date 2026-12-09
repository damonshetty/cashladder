export interface Meta {
  name: string;
  tagline: string;
  disclaimer: string;
  asOf: string;
  seed: number;
  explainer: string;
  explainerVersion: string;
  pin: string;
  pinVersion: string;
  proposal: string;
  proposalVersion: string;
  modelName: string;
  exampleSignOff: string;
}

export interface Fund {
  id: string;
  name: string;
  currency: string;
  buffer: number;
  idleThreshold: number;
  cash: number;
  paysDividends: boolean;
}

export interface LadderDay {
  date: string;
  horizon: number;
  knownNet: number;
  forecastUncertain: number;
  closingP10: number;
  closingP50: number;
  closingP90: number;
  shortfallPercent: number;
  flagKind: string | null;
}

export interface Ladder {
  fundId: string;
  fundName: string;
  currency: string;
  asOf: string;
  openingCash: number;
  buffer: number;
  idleThreshold: number;
  modelName: string;
  modelVersion: string;
  days: LadderDay[];
}

export interface Citation {
  id: string;
  type: string;
  valueDate: string;
  amount: number;
  narrative: string;
}

export interface Driver {
  name: string;
  value: number;
  raw: number;
}

export interface Flag {
  id: string;
  fundId: string;
  fundName: string;
  kind: string;
  valueDate: string;
  actionId: string;
  actionKind: string;
  actionAmount: number;
  summary: string;
  status: string;
  explanation: string;
  explainerProvider: string;
  explainerVersion: string;
  usedFallback: boolean;
  context: {
    citations: Citation[];
    drivers: Driver[];
    linearAttribution: number;
    modelName: string;
    shortfallPercent: number;
    closingP10: number;
    closingP50: number;
    closingP90: number;
  };
}

export interface ActionItem {
  id: string;
  flagId: string;
  fundId: string;
  fundName: string;
  kind: string;
  amount: number;
  valueDate: string;
  summary: string;
  status: string;
  actor: string | null;
  note: string | null;
}

export interface ModelScore {
  name: string;
  displayName: string;
  version: string;
  mae: number;
  pinball: number;
  pinballAtMedian: number;
  coverage: number;
  pinballBefore: number;
  coverageBefore: number;
  pinballAfter: number;
  coverageAfter: number;
  intervalMethod: string;
  points: number;
}

export interface IntervalComparison {
  model: string;
  pinballBefore: number;
  coverageBefore: number;
  pinballAfter: number;
  coverageAfter: number;
  marginMet: boolean;
  signedOff: boolean;
  outcome: string;
  reason: string;
}

export interface Promotion {
  challenger: string;
  against: string;
  challengerMae: number;
  incumbentMae: number;
  maeImprovement: number;
  marginMet: boolean;
  signedOff: boolean;
  outcome: string;
  reason: string;
}

export interface Scorecard {
  report: {
    champion: string;
    championVersion: string;
    productionPin: string;
    productionPinVersion: string;
    exampleSignOff: { model: string; version: string; label: string; isLiveApproval: boolean };
    intervals: IntervalComparison[];
    originsScored: number;
    pointsScored: number;
    primaryMetric: string;
    nominalCoverage: number;
    maeMargin: number;
    minCoverage: number;
    models: ModelScore[];
    promotions: Promotion[];
    championByHorizon: { horizon: number; mae: number; points: number }[];
    championByFund: { fundId: string; mae: number; points: number }[];
    drift: {
      maxPsi: number;
      psiBand: string;
      rollingMae: number;
      rollingRatio: number;
      retrainRecommended: boolean;
      reason: string;
      byFund: { fundId: string; psiNet: number; psiSubscriptions: number; psiRedemptions: number }[];
    };
  };
  policy: string;
  previousClose: LockScore;
  horizonLock: LockScore;
}

export interface LockScore {
  lockedOn: string;
  horizon: number;
  mae: number;
  pinball: number;
  coverage: number;
  days: { fundId: string; date: string; predictedP50: number; actualClosing: number }[];
}

export interface LogEntry {
  seq: number;
  occurredAt: string;
  eventType: string;
  actor: string;
  payloadJson: string;
  rowHash: string;
}

export interface DriftPoint {
  date: string;
  dayIndex: number;
  funds: {
    fundId: string;
    psiNet: number;
    psiSubscriptions: number;
    psiRedemptions: number;
    rollingMae: number | null;
    band: string;
  }[];
}

export interface BandHit {
  fundId: string;
  fundName: string;
  flow: string;
  psi: number;
}

export interface RefitResult {
  challenger: string;
  against: string;
  outcome: string;
  reason: string;
  challengerMae: number;
  incumbentMae: number;
  maeImprovement: number;
  marginMet: boolean;
  signedOff: boolean;
  pinReplaced: boolean;
  actor: string | null;
}

export interface DriftPage {
  psiWatch: number;
  psiRetrain: number;
  rollingRatioRetrain: number;
  regimeDate: string;
  regimeFundId: string;
  regimeNote: string;
  snapshot: Scorecard['report']['drift'];
  series: DriftPoint[];
  inRetrainBand: BandHit[];
  rollingErrorSeries: boolean;
  lastRefit: RefitResult | null;
}

export interface CaseScore {
  id: string;
  kind: string;
  passed: boolean | null;
  latencyMs: number | null;
  note: string | null;
}

export interface ProviderEval {
  providerId: string;
  displayName: string;
  version: string;
  status: string;
  reason: string | null;
  faithfulnessPassed: number | null;
  faithfulnessTotal: number | null;
  refusalsPassed: number | null;
  refusalsTotal: number | null;
  injectionPassed: number | null;
  injectionTotal: number | null;
  meanLatencyMs: number | null;
  inputTokens: number | null;
  outputTokens: number | null;
  costUsd: number | null;
  callsMissingUsage: number | null;
  costCapUsd: number | null;
  skipped: number;
  cases: CaseScore[];
}

export interface ExplainerPromotion {
  providerId: string;
  against: string;
  outcome: string;
  reason: string;
  marginMet: boolean;
  signedOff: boolean;
}

export interface ExplainerEval {
  servedProvider: string;
  servedVersion: string;
  rule: string;
  providers: ProviderEval[];
  promotions: ExplainerPromotion[];
}

export interface ComponentVersion {
  kind: string;
  name: string;
  displayName: string;
  version: string;
  sha256: string;
  text: string;
}

export interface DecisionRow {
  subject: string;
  version: string;
  sha256: string;
  against: string;
  outcome: string;
  actor: string;
  when: string | null;
  reason: string;
  liveApproval: boolean;
}

export interface HistoryEvalRow {
  kind: string;
  subject: string;
  version: string;
  sha256: string;
  status: string;
  mae: number | null;
  pinball: number | null;
  coverage: number | null;
  faithfulnessPassed: number | null;
  faithfulnessTotal: number | null;
  refusalsPassed: number | null;
  refusalsTotal: number | null;
  injectionPassed: number | null;
  injectionTotal: number | null;
  meanLatencyMs: number | null;
}

export interface HistoryRefit {
  challenger: string;
  against: string;
  outcome: string;
  actor: string;
  when: string | null;
  reason: string;
  pinReplaced: boolean;
  challengerMae: number | null;
  incumbentMae: number | null;
}

export interface HistoryPage {
  models: ComponentVersion[];
  prompts: ComponentVersion[];
  evaluations: HistoryEvalRow[];
  decisions: DecisionRow[];
  refits: HistoryRefit[];
}

export function gbp(value: number): string {
  return new Intl.NumberFormat('en-GB', {
    style: 'currency',
    currency: 'GBP',
    maximumFractionDigits: 0,
  }).format(value);
}

export function gbpExact(value: number): string {
  return new Intl.NumberFormat('en-GB', {
    style: 'currency',
    currency: 'GBP',
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(value);
}

export function pct(value: number): string {
  return new Intl.NumberFormat('en-GB', {
    style: 'percent',
    minimumFractionDigits: 1,
    maximumFractionDigits: 1,
  }).format(value);
}
