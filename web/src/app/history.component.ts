import { NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';
import { HistoryPage, gbp, pct } from './models';

@Component({
  selector: 'app-history',
  standalone: true,
  imports: [NgClass],
  template: `
    <h1>Version history</h1>
    <p class="sub">Model and prompt versions, the evaluation behind them, and who promoted or rejected each one. The hash is SHA-256 of the definition or the prompt text, not of fitted weights.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (page) {
      <div class="card" style="margin-bottom: 12px">
        <h2>Decisions</h2>
        <table>
          <thead>
            <tr><th>Subject</th><th>Against</th><th>Outcome</th><th>Who</th><th>When</th></tr>
          </thead>
          <tbody>
            @for (row of page.decisions; track row.subject + row.outcome + row.actor) {
              <tr>
                <td>{{ row.subject }}<div class="note">{{ row.version }}</div></td>
                <td>{{ row.against || '—' }}</td>
                <td><span class="pill" [ngClass]="row.outcome">{{ row.outcome === 'example' ? 'example' : row.outcome }}</span></td>
                <td>{{ row.actor }}{{ row.liveApproval ? '' : row.outcome === 'example' ? ' · not a live approval' : '' }}</td>
                <td>{{ row.when || '—' }}</td>
              </tr>
              <tr>
                <td colspan="5" class="note">{{ row.reason }} <span class="hash">{{ row.sha256 }}</span></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <div class="card" style="margin-bottom: 12px">
        <h2>Evaluations</h2>
        <table>
          <thead><tr><th>Subject</th><th>Status</th><th>Result</th></tr></thead>
          <tbody>
            @for (row of page.evaluations; track row.kind + row.subject) {
              <tr>
                <td>{{ row.subject }}<div class="note">{{ row.version }}</div></td>
                <td><span class="pill" [ngClass]="row.status">{{ row.status === 'not_run' ? 'not run' : row.status }}</span></td>
                <td>{{ result(row) }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <div class="grid two">
        <article class="card">
          <h2>Model versions</h2>
          @for (model of page.models; track model.name) {
            <p><strong>{{ model.displayName }}</strong> {{ model.version }}</p>
            <p class="hash">{{ model.sha256 }}</p>
            <p class="note">{{ model.text }}</p>
          }
        </article>
        <article class="card">
          <h2>Prompt versions</h2>
          @for (prompt of page.prompts; track prompt.name) {
            <p><strong>{{ prompt.displayName }}</strong> {{ prompt.version }}</p>
            <p class="hash">{{ prompt.sha256 }}</p>
            <p class="note">{{ prompt.text }}</p>
          }
        </article>
      </div>
      <div class="card" style="margin-top: 12px">
        <h2>Refit evaluations</h2>
        @if (page.refits.length === 0) {
          <p class="note">No refit has been run in this process.</p>
        } @else {
          @for (row of page.refits; track row.when) {
            <p>
              <span class="pill" [ngClass]="row.outcome">{{ row.outcome }}</span>
              {{ row.challenger }} against {{ row.against }} by {{ row.actor }}.
              Pin replaced: {{ row.pinReplaced ? 'yes' : 'no' }}.
              {{ row.reason }}
            </p>
          }
        }
      </div>
    }
  `,
})
export class HistoryComponent {
  private readonly api = inject(ApiService);
  page: HistoryPage | null = null;
  error = '';
  readonly money = gbp;
  readonly percent = pct;

  constructor() {
    this.api.history().subscribe({
      next: (page) => (this.page = page),
      error: () => (this.error = 'The version history could not be loaded.'),
    });
  }

  result(row: HistoryPage['evaluations'][number]) {
    if (row.status === 'not_run') {
      return 'not run';
    }
    if (row.kind === 'model' && row.mae !== null && row.pinball !== null && row.coverage !== null) {
      return `MAE ${gbp(row.mae)}, pinball ${gbp(row.pinball)}, coverage ${pct(row.coverage)}`;
    }
    if (row.faithfulnessPassed === null || row.faithfulnessTotal === null) {
      return 'not run';
    }
    const latency = row.meanLatencyMs === null ? '' : `, mean latency ${row.meanLatencyMs.toFixed(1)} ms`;
    return `Faithfulness ${row.faithfulnessPassed}/${row.faithfulnessTotal}, refusals ${row.refusalsPassed}/${row.refusalsTotal}, injection ${row.injectionPassed}/${row.injectionTotal}${latency}`;
  }
}
