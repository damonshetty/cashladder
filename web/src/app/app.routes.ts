import { Routes } from '@angular/router';
import { AboutComponent } from './about.component';
import { DriftComponent } from './drift.component';
import { EvalComponent } from './eval.component';
import { ComparisonComponent } from './comparison.component';
import { FlagDetailComponent } from './flag-detail.component';
import { FlagsComponent } from './flags.component';
import { HistoryComponent } from './history.component';
import { LadderComponent } from './ladder.component';
import { LogComponent } from './log.component';
import { QueueComponent } from './queue.component';
import { ScorecardComponent } from './scorecard.component';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'ladder' },
  { path: 'ladder', component: LadderComponent },
  { path: 'flags', component: FlagsComponent },
  { path: 'flags/:id', component: FlagDetailComponent },
  { path: 'queue', component: QueueComponent },
  { path: 'scorecard', component: ScorecardComponent },
  { path: 'drift', component: DriftComponent },
  { path: 'eval', component: EvalComponent },
  { path: 'comparison', component: ComparisonComponent },
  { path: 'history', component: HistoryComponent },
  { path: 'log', component: LogComponent },
  { path: 'about', component: AboutComponent },
];
