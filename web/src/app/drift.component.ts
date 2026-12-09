import { DecimalPipe, NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';
import { DriftPage, gbp } from './models';

@Component({
  selector: 'app-drift',
  standalone: true,
  imports: [DecimalPipe, NgClass],
  template: `
    <h1>Drift monitor</h1>
    <p class="sub">Population stability and rolling forecast error through the synthetic history. A refit is only an evaluation until the margin is cleared and a person signs off.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (page) {
      <div class="card" style="margin-bottom: 12px">
        <p>
          <span class="pill" [ngClass]="page.snapshot.psiBand">{{ page.snapshot.psiBand }}</span>
          Watch {{ page.psiWatch | number: '1.2-2' }} · retrain {{ page.psiRetrain | number: '1.2-2' }} ·
          rolling-error ratio {{ page.snapshot.rollingRatio | number: '1.2-2' }} against a retrain line of {{ page.rollingRatioRetrain | number: '1.2-2' }}.
        </p>
        <p>{{ page.snapshot.reason }}</p>
        <p class="note">Regime date {{ page.regimeDate }}. {{ page.regimeNote }}</p>
        @if (page.inRetrainBand.length === 0) {
          <p>No fund flow is in the retrain band at the latest cut.</p>
        } @else {
          <p>In the retrain band now:</p>
          <ul>
            @for (hit of page.inRetrainBand; track hit.fundId + hit.flow) {
              <li>{{ hit.fundName }} {{ hit.flow }} PSI {{ hit.psi | number: '1.2-2' }}</li>
            }
          </ul>
        }
      </div>

      <div class="grid two" style="margin-bottom: 12px">
        <article class="card">
          <h2>Subscriptions PSI</h2>
          <svg class="chart" viewBox="0 0 760 220" role="img" aria-label="Subscription PSI over time">
            <line [attr.x1]="pad" [attr.x2]="width - pad" [attr.y1]="yPsi(page.psiRetrain)" [attr.y2]="yPsi(page.psiRetrain)" stroke="#8d3418" stroke-dasharray="4 4" />
            <line [attr.x1]="pad" [attr.x2]="width - pad" [attr.y1]="yPsi(page.psiWatch)" [attr.y2]="yPsi(page.psiWatch)" stroke="#8a5a12" stroke-dasharray="4 4" />
            @if (regimeX !== null) {
              <line [attr.x1]="regimeX" [attr.x2]="regimeX" y1="16" [attr.y2]="base" stroke="#1b3c38" stroke-dasharray="2 3" />
            }
            @for (fund of fundIds; track fund; let i = $index) {
              <polyline [attr.points]="psiLine('psiSubscriptions', i)" fill="none" [attr.stroke]="colors[i]" stroke-width="2" />
            }
          </svg>
          <p class="note">Rust dash is the retrain band ({{ page.psiRetrain | number: '1.2-2' }}). Gold dash is watch. The teal dash is the planted regime date. Northwind can sit far above the band after that date; the table has the level.</p>
          <p class="note">
            @for (fund of fundIds; track fund; let i = $index) {
              <span [style.color]="colors[i]">{{ fund }} </span>
            }
          </p>
        </article>
        <article class="card">
          <h2>Rolling forecast error</h2>
          @if (page.rollingErrorSeries) {
            <svg class="chart" viewBox="0 0 760 220" role="img" aria-label="Rolling forecast error by fund">
              @for (fund of fundIds; track fund; let i = $index) {
                <polyline [attr.points]="maeLine(i)" fill="none" [attr.stroke]="colors[i]" stroke-width="2" />
              }
            </svg>
            <p class="note">Mean absolute error of the champion on the last 20 scored origins, by fund. Latest pooled rolling error {{ money(page.snapshot.rollingMae) }}, ratio {{ page.snapshot.rollingRatio | number: '1.2-2' }}.</p>
          } @else {
            <p>The walk-forward file on this process does not include per-origin errors, so there is no error path to draw.</p>
            <p class="note">Latest pooled rolling error {{ money(page.snapshot.rollingMae) }}, ratio {{ page.snapshot.rollingRatio | number: '1.2-2' }}.</p>
          }
        </article>
      </div>

      <div class="card" style="margin-bottom: 12px">
        <h2>Net and redemptions</h2>
        <svg class="chart" viewBox="0 0 760 220" role="img" aria-label="Net PSI over time">
          @for (fund of fundIds; track fund; let i = $index) {
            <polyline [attr.points]="psiLine('psiNet', i)" fill="none" [attr.stroke]="colors[i]" stroke-width="2" />
          }
        </svg>
        <p class="note">Net PSI. The same colours as the subscription chart.</p>
        <svg class="chart" viewBox="0 0 760 220" role="img" aria-label="Redemption PSI over time">
          @for (fund of fundIds; track fund; let i = $index) {
            <polyline [attr.points]="psiLine('psiRedemptions', i)" fill="none" [attr.stroke]="colors[i]" stroke-width="2" />
          }
        </svg>
        <p class="note">Redemption PSI.</p>
      </div>

      <div class="card" style="margin-bottom: 12px">
        <h2>Latest cut</h2>
        <table>
          <thead>
            <tr><th>Fund</th><th>Band</th><th class="num">Net</th><th class="num">Subscriptions</th><th class="num">Redemptions</th><th class="num">Rolling error</th></tr>
          </thead>
          <tbody>
            @for (fund of latestFunds; track fund.fundId) {
              <tr>
                <td>{{ fund.fundId }}</td>
                <td><span class="pill" [ngClass]="fund.band">{{ fund.band }}</span></td>
                <td class="num">{{ fund.psiNet | number: '1.2-2' }}</td>
                <td class="num">{{ fund.psiSubscriptions | number: '1.2-2' }}</td>
                <td class="num">{{ fund.psiRedemptions | number: '1.2-2' }}</td>
                <td class="num">{{ fund.rollingMae === null ? '—' : money(fund.rollingMae) }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="card">
        <h2>Run refit</h2>
        <p class="note">This records an evaluation of the champion on a recent window. It replaces the pin only when the margin is cleared and the box is ticked.</p>
        <label for="actor">Your name</label>
        <input id="actor" [value]="actor" (input)="actor = asInput($event)" />
        <label style="margin-top: 8px"><input type="checkbox" style="width: auto" (change)="signOff = asChecked($event)" /> Sign off if the refit clears the margin</label>
        <button class="btn primary" style="margin-top: 8px" (click)="retrain()">Run refit</button>
        @if (retrainMessage) { <p class="note">{{ retrainMessage }}</p> }
        @if (page.lastRefit) {
          <p>
            <span class="pill" [ngClass]="page.lastRefit.outcome">{{ page.lastRefit.outcome }}</span>
            Last refit by {{ page.lastRefit.actor }}: {{ page.lastRefit.reason }}
            Pin replaced: {{ page.lastRefit.pinReplaced ? 'yes' : 'no' }}.
            Recent MAE {{ money(page.lastRefit.challengerMae) }}, full-window MAE {{ money(page.lastRefit.incumbentMae) }}.
          </p>
        } @else if (!retrainMessage) {
          <p class="note">No refit has been run in this process.</p>
        }
      </div>
    }
  `,
})
export class DriftComponent {
  private readonly api = inject(ApiService);
  page: DriftPage | null = null;
  error = '';
  actor = '';
  signOff = false;
  retrainMessage = '';
  readonly money = gbp;
  readonly colors = ['#1b3c38', '#8d3418', '#8a5a12'];
  readonly width = 760;
  readonly height = 220;
  readonly pad = 28;
  readonly base = 196;

  constructor() {
    this.reload();
  }

  get fundIds(): string[] {
    return this.page?.series[0]?.funds.map((fund) => fund.fundId) ?? [];
  }

  get latestFunds() {
    return this.page?.series.at(-1)?.funds ?? [];
  }

  get psiMax(): number {
    const page = this.page;
    if (!page) {
      return 1;
    }
    let max = page.psiRetrain;
    for (const point of page.series) {
      for (const fund of point.funds) {
        max = Math.max(max, fund.psiNet, fund.psiSubscriptions, fund.psiRedemptions);
      }
    }
    return max * 1.05;
  }

  get regimeX(): number | null {
    const page = this.page;
    if (!page || page.series.length === 0) {
      return null;
    }
    const index = page.series.findIndex((point) => point.date >= page.regimeDate);
    if (index < 0) {
      return null;
    }
    return this.x(index, page.series.length);
  }

  asInput(event: Event) {
    return (event.target as HTMLInputElement).value;
  }

  asChecked(event: Event) {
    return (event.target as HTMLInputElement).checked;
  }

  yPsi(value: number) {
    const span = this.base - 16;
    return this.base - (value / this.psiMax) * span;
  }

  psiLine(flow: 'psiNet' | 'psiSubscriptions' | 'psiRedemptions', fundIndex: number) {
    const series = this.page?.series ?? [];
    return series
      .map((point, index) => `${this.x(index, series.length)},${this.yPsi(point.funds[fundIndex][flow])}`)
      .join(' ');
  }

  maeLine(fundIndex: number) {
    const series = (this.page?.series ?? []).filter((point) => point.funds[fundIndex]?.rollingMae !== null);
    const max = Math.max(1, ...series.map((point) => point.funds[fundIndex].rollingMae ?? 0));
    return series
      .map((point, index) => {
        const value = point.funds[fundIndex].rollingMae ?? 0;
        const y = this.base - (value / (max * 1.05)) * (this.base - 16);
        return `${this.x(index, series.length)},${y}`;
      })
      .join(' ');
  }

  retrain() {
    if (!this.actor.trim()) {
      this.retrainMessage = 'Enter your name first.';
      return;
    }
    this.retrainMessage = 'Fitting…';
    this.api.retrain(this.actor.trim(), this.signOff).subscribe({
      next: (result) => {
        this.retrainMessage = `${result.outcome}. ${result.reason} Pin replaced: ${result.pinReplaced ? 'yes' : 'no'}.`;
        this.reload();
      },
      error: () => (this.retrainMessage = 'The refit did not finish.'),
    });
  }

  private reload() {
    this.api.drift().subscribe({
      next: (page) => (this.page = page),
      error: () => (this.error = 'The drift monitor could not be loaded.'),
    });
  }

  private x(index: number, count: number) {
    if (count <= 1) {
      return this.pad;
    }
    return this.pad + (index / (count - 1)) * (this.width - this.pad * 2);
  }
}
