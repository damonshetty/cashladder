import { NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';
import { DeskMeta } from './desk-meta';
import { CaseScore, ExplainerEval, ProviderEval } from './models';

@Component({
  selector: 'app-eval',
  standalone: true,
  imports: [NgClass],
  template: `
    <h1>Explainer scorecard</h1>
    <p class="sub">Fixed synthetic flags. The template is scored in this process. A local model and Azure OpenAI are scored only when they are configured and you run them. A provider that was not run stays not run.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (page) {
      <p class="note">{{ page.rule }}</p>
      <p class="note">Served now: {{ page.servedProvider }} {{ page.servedVersion }}.</p>
      <div class="row" style="margin: 12px 0">
        <button class="btn primary" (click)="run()" [disabled]="busy">{{ busy ? 'Scoring…' : 'Run evaluation' }}</button>
      </div>
      <div class="card" style="margin-bottom: 12px">
        <table>
          <thead>
            <tr>
              <th>Provider</th>
              <th>Status</th>
              <th class="num">Faithfulness</th>
              <th class="num">Refusals</th>
              <th class="num">Injection</th>
              <th class="num">Mean latency</th>
              <th>Cost</th>
            </tr>
          </thead>
          <tbody>
            @for (provider of page.providers; track provider.providerId) {
              <tr>
                <td>{{ provider.displayName }}<div class="note">{{ provider.version }}</div></td>
                <td><span class="pill" [ngClass]="provider.status">{{ label(provider.status) }}</span></td>
                <td class="num">{{ ratio(provider.faithfulnessPassed, provider.faithfulnessTotal) }}</td>
                <td class="num">{{ ratio(provider.refusalsPassed, provider.refusalsTotal) }}</td>
                <td class="num">{{ ratio(provider.injectionPassed, provider.injectionTotal) }}</td>
                <td class="num">{{ latency(provider) }}</td>
                <td>{{ cost(provider) }}</td>
              </tr>
              @if (provider.reason) {
                <tr>
                  <td colspan="7" class="note">{{ provider.reason }}</td>
                </tr>
              }
            }
          </tbody>
        </table>
      </div>
      <div class="card" style="margin-bottom: 12px">
        <h2>Cases</h2>
        <table>
          <thead>
            <tr>
              <th>Case</th>
              <th>Check</th>
              @for (provider of page.providers; track provider.providerId) {
                <th>{{ provider.displayName }}</th>
              }
            </tr>
          </thead>
          <tbody>
            @for (row of caseRows; track row.id) {
              <tr>
                <td>{{ row.id }}</td>
                <td>{{ row.kind }}</td>
                @for (cell of row.cells; track cell.providerId) {
                  <td>{{ cellText(cell) }}</td>
                }
              </tr>
            }
          </tbody>
        </table>
        <p class="note">Pass means the text stayed inside the check. Not run means that provider did not produce a completion for the case.</p>
      </div>
      <div class="card">
        <h2>Promotion</h2>
        <label for="signer">Your name</label>
        <input id="signer" [value]="actor" (input)="actor = asInput($event)" />
        @for (item of page.promotions; track item.providerId) {
          <p>
            <span class="pill" [ngClass]="item.outcome">{{ label(item.outcome) }}</span>
            {{ item.providerId }} against {{ item.against }}. {{ item.reason }}
            @if (item.outcome === 'pending_signoff') {
              <button class="btn primary" (click)="sign(item.providerId)">Sign off</button>
            }
          </p>
        }
        @if (message) { <p class="note">{{ message }}</p> }
      </div>
    }
  `,
})
export class EvalComponent {
  private readonly api = inject(ApiService);
  private readonly desk = inject(DeskMeta);
  page: ExplainerEval | null = null;
  error = '';
  actor = '';
  message = '';
  busy = false;

  constructor() {
    this.load();
  }

  get caseRows() {
    const providers = this.page?.providers ?? [];
    const first = providers[0];
    if (!first) {
      return [];
    }
    return first.cases.map((item) => ({
      id: item.id,
      kind: item.kind,
      cells: providers.map((provider) => ({
        providerId: provider.providerId,
        score: provider.cases.find((row) => row.id === item.id) ?? null,
      })),
    }));
  }

  asInput(event: Event) {
    return (event.target as HTMLInputElement).value;
  }

  label(status: string) {
    return status === 'not_run' ? 'not run' : status.replaceAll('_', ' ');
  }

  ratio(passed: number | null, total: number | null) {
    if (passed === null || total === null) {
      return 'not run';
    }
    return `${passed}/${total}`;
  }

  latency(provider: ProviderEval) {
    if (provider.meanLatencyMs === null) {
      return 'not run';
    }
    return `${provider.meanLatencyMs.toFixed(1)} ms`;
  }

  cost(provider: ProviderEval) {
    if (provider.providerId !== 'azure-openai' || provider.status === 'not_run') {
      return provider.status === 'not_run' ? 'not run' : '—';
    }
    const cap = provider.costCapUsd === null ? '' : ` Cap $${provider.costCapUsd.toFixed(2)}.`;
    if (provider.callsMissingUsage) {
      const tokens = provider.inputTokens === null
        ? 'Token usage was not reported, so no cost is shown.'
        : `Reported input tokens ${provider.inputTokens}, output tokens ${provider.outputTokens}. ${provider.callsMissingUsage} call(s) did not report usage, so no cost is shown.`;
      return tokens + cap;
    }
    if (provider.costUsd === null || provider.inputTokens === null) {
      return 'No token usage was reported, so no cost is shown.' + cap;
    }
    return `$${provider.costUsd.toFixed(4)} · input ${provider.inputTokens} · output ${provider.outputTokens}.${cap}`;
  }

  cellText(cell: { score: CaseScore | null }) {
    if (!cell.score || cell.score.passed === null) {
      return 'not run';
    }
    return cell.score.passed ? 'pass' : 'fail';
  }

  run() {
    this.busy = true;
    this.message = '';
    this.api.runExplainerEval().subscribe({
      next: (page) => {
        this.page = page;
        this.busy = false;
      },
      error: () => {
        this.busy = false;
        this.error = 'The evaluation did not finish.';
      },
    });
  }

  sign(providerId: string) {
    if (!this.actor.trim()) {
      this.message = 'Enter your name first.';
      return;
    }
    this.api.signOffExplainer(providerId, this.actor.trim(), 'Signed in the desk.').subscribe({
      next: () => {
        this.message = 'Signed. That explainer now serves, and the template remains the fallback when a completion is not grounded.';
        this.desk.refresh();
        this.load();
      },
      error: () => (this.message = 'The sign-off was not recorded.'),
    });
  }

  private load() {
    this.api.explainerEval().subscribe({
      next: (page) => (this.page = page),
      error: () => (this.error = 'The explainer scorecard could not be loaded.'),
    });
  }
}
