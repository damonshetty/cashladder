import { Routes } from '@angular/router';
import { FlagDetailComponent } from './flag-detail.component';
import { FlagsComponent } from './flags.component';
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
  { path: 'log', component: LogComponent },
];
