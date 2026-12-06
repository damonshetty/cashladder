import { DecimalPipe, NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';
import { DeskMeta } from './desk-meta';
import { Scorecard, gbp, pct } from './models';

@Component({
  selector: 'app-scorecard',
  standalone: true,
  imports: [DecimalPipe, NgClass],
  template: `
    <h1>Model scorecard</h1>
    <p class="sub">Walk-forward on the synthetic history. A challenger is promoted only if it beats the champion by the margin and a person signs off.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (card) {
      <p class="note">{{ card.report.primaryMetric }}</p>
      <p class="note">{{ card.report.originsScored }} origins · {{ card.report.pointsScored }} points · nominal interval {{ percent(card.report.nominalCoverage) }} · margin {{ percent(card.report.maeMargin) }}</p>
      <p class="note">Production pin {{ card.report.productionPinVersion }}. {{ card.report.exampleSignOff.label }}</p>
      <div class="grid three" style="margin: 12px 0">
        @for (model of card.report.models; track model.name) {
          <article class="card" [style.outline]="model.name === card.report.productionPin ? '2px solid #1b3c38' : 'none'">
            <div class="row" style="justify-content: space-between">
              <strong>{{ model.displayName }}</strong>
              @if (model.name === card.report.productionPin) { <span class="pill promoted">pin</span> }
              @if (model.name === card.report.champion && model.name !== card.report.productionPin) { <span class="pill pending_signoff">leading proposal</span> }
            </div>
            <p>MAE {{ money(model.mae) }}</p>
            <p>Pinball before {{ money(model.pinballBefore) }} · after {{ money(model.pinballAfter) }}</p>
            <p>Coverage before {{ percent(model.coverageBefore) }} · after {{ percent(model.coverageAfter) }}</p>
            <p class="note">{{ model.version }} · intervals {{ model.intervalMethod }}</p>
          </article>
        }
      </div>
      <div class="card" style="margin-bottom: 12px">
        <h2>Promotion</h2>
        <p class="note">{{ card.policy }}</p>
        <label for="signer">Your name</label>
        <input id="signer" [value]="actor" (input)="actor = asInput($event)" />
        @for (item of card.report.promotions; track item.challenger + item.against) {
          <p>
            <span class="pill" [ngClass]="item.outcome">{{ item.outcome }}</span>
            {{ item.challenger }} against {{ item.against }}, MAE change {{ percent(item.maeImprovement) }}.
            {{ item.reason }}
            @if (item.outcome === 'pending_signoff') {
              <button class="btn primary" (click)="signModel(item.challenger)">Sign off</button>
            }
          </p>
        }
        <h2>Interval calibration</h2>
        <p class="note">Before is the residual quantile band. After is split conformal, fit only on past residuals. It is served only if it clears the margin and a person signs it.</p>
        @for (interval of card.report.intervals; track interval.model) {
          <p>
            <span class="pill" [ngClass]="interval.outcome">{{ interval.outcome }}</span>
            {{ interval.model }}: pinball {{ money(interval.pinballBefore) }} to {{ money(interval.pinballAfter) }},
            coverage {{ percent(interval.coverageBefore) }} to {{ percent(interval.coverageAfter) }}.
            {{ interval.reason }}
            @if (interval.outcome === 'pending_signoff') {
              <button class="btn primary" (click)="signInterval(interval.model)">Sign off calibration</button>
            }
          </p>
        }
        @if (signMessage) { <p class="note">{{ signMessage }}</p> }
      </div>
      <div class="grid two">
        <article class="card">
          <h2>Drift</h2>
          <p><span class="pill" [ngClass]="card.report.drift.psiBand">{{ card.report.drift.psiBand }}</span>
            Max PSI {{ card.report.drift.maxPsi | number: '1.2-2' }}. Rolling error ratio {{ card.report.drift.rollingRatio | number: '1.2-2' }}.</p>
          <p>{{ card.report.drift.reason }}</p>
          <table>
            <thead><tr><th>Fund</th><th class="num">Net</th><th class="num">Subscriptions</th><th class="num">Redemptions</th></tr></thead>
            <tbody>
              @for (fund of card.report.drift.byFund; track fund.fundId) {
                <tr>
                  <td>{{ fund.fundId }}</td>
                  <td class="num">{{ fund.psiNet | number: '1.2-2' }}</td>
                  <td class="num">{{ fund.psiSubscriptions | number: '1.2-2' }}</td>
                  <td class="num">{{ fund.psiRedemptions | number: '1.2-2' }}</td>
                </tr>
              }
            </tbody>
          </table>
          <div style="margin-top: 12px">
            <label for="actor">Your name, if you run a refit</label>
            <input id="actor" [value]="actor" (input)="actor = asInput($event)" />
            <label style="margin-top: 8px"><input type="checkbox" style="width: auto" (change)="signOff = asChecked($event)" /> Sign off if the refit clears the margin</label>
            <button class="btn primary" style="margin-top: 8px" (click)="retrain()">Run refit</button>
            @if (retrainMessage) { <p class="note">{{ retrainMessage }}</p> }
          </div>
        </article>
        <article class="card">
          <h2>Locked forecast, scored later</h2>
          <p class="note">Previous cut-off {{ card.previousClose.lockedOn }}, horizon {{ card.previousClose.horizon }}. MAE {{ money(card.previousClose.mae) }}, coverage {{ percent(card.previousClose.coverage) }}.</p>
          <p class="note">Ten-day lock {{ card.horizonLock.lockedOn }}. MAE {{ money(card.horizonLock.mae) }}, coverage {{ percent(card.horizonLock.coverage) }}.</p>
          <table>
            <thead><tr><th>Fund</th><th>Date</th><th class="num">Predicted</th><th class="num">Actual</th></tr></thead>
            <tbody>
              @for (day of card.previousClose.days; track day.fundId + day.date) {
                <tr>
                  <td>{{ day.fundId }}</td>
                  <td>{{ day.date }}</td>
                  <td class="num">{{ money(day.predictedP50) }}</td>
                  <td class="num">{{ money(day.actualClosing) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </article>
      </div>
    }
  `,
})
export class ScorecardComponent {
  private readonly api = inject(ApiService);
  private readonly desk = inject(DeskMeta);
  card: Scorecard | null = null;
  error = '';
  actor = '';
  signOff = false;
  retrainMessage = '';
  signMessage = '';
  readonly money = gbp;
  readonly percent = pct;

  constructor() {
    this.reload();
  }

  private reload() {
    this.api.scorecard().subscribe({
      next: (card) => (this.card = card),
      error: () => (this.error = 'The scorecard could not be loaded.'),
    });
  }

  asInput(event: Event) {
    return (event.target as HTMLInputElement).value;
  }

  asChecked(event: Event) {
    return (event.target as HTMLInputElement).checked;
  }

  signModel(challenger: string) {
    if (!this.actor.trim()) {
      this.signMessage = 'Enter your name first.';
      return;
    }
    this.api.signOff(challenger, this.actor.trim(), 'Signed in the desk.').subscribe({
      next: () => {
        this.signMessage = 'Signed. The pin now serves that model.';
        this.desk.refresh();
        this.reload();
      },
      error: () => (this.signMessage = 'The sign-off was not recorded.'),
    });
  }

  signInterval(model: string) {
    if (!this.actor.trim()) {
      this.signMessage = 'Enter your name first.';
      return;
    }
    this.api.signOffInterval(model, this.actor.trim(), 'Signed the calibrated intervals.').subscribe({
      next: () => {
        this.signMessage = 'Calibration signed.';
        this.desk.refresh();
        this.reload();
      },
      error: () => (this.signMessage = 'The calibration sign-off was not recorded.'),
    });
  }

  retrain() {
    if (!this.actor.trim()) {
      this.retrainMessage = 'Enter your name first.';
      return;
    }
    this.retrainMessage = 'Fitting…';
    this.api.retrain(this.actor.trim(), this.signOff).subscribe({
      next: (result) => {
        this.retrainMessage = `${result.outcome}. ${result.reason} Recent MAE ${gbp(result.challengerMae)}, full-window MAE ${gbp(result.incumbentMae)}.`;
      },
      error: () => (this.retrainMessage = 'The refit did not finish.'),
    });
  }
}
