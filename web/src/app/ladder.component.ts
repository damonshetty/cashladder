import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from './api.service';
import { DeskMeta } from './desk-meta';
import { Fund, Ladder, gbp } from './models';

@Component({
  selector: 'app-ladder',
  standalone: true,
  imports: [RouterLink],
  template: `
    <section class="card" style="margin-bottom: 16px">
      <h1>What's in this demo</h1>
      <p class="sub">{{ desk.meta()?.disclaimer }}</p>
      <div class="grid three">
        @for (item of tour; track item.title) {
          <a class="card" [routerLink]="item.link" [fragment]="item.fragment">
            <strong>{{ item.title }}</strong>
            <p class="note">{{ item.text }}</p>
          </a>
        }
      </div>
    </section>
    <h1 id="ladder">Cash ladder</h1>
    <p class="sub">Next 10 business days. The band is the published interval around closing cash. Known flows are booked; the uncertain part is the forecast.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    <div class="row" style="margin-bottom: 14px">
      @for (fund of funds; track fund.id) {
        <button class="chip" [class.on]="fund.id === selected" (click)="select(fund.id)">{{ fund.name }}</button>
      }
    </div>
    @if (ladder) {
      <div class="card" style="margin-bottom: 12px">
        <div class="row" style="justify-content: space-between">
          <div>
            <strong>{{ ladder.fundName }}</strong>
            <div class="note">Cut-off cash {{ money(ladder.openingCash) }} · buffer {{ money(ladder.buffer) }} · idle {{ money(ladder.idleThreshold) }}</div>
          </div>
          <div class="note">{{ ladder.modelName }} · {{ ladder.modelVersion }}</div>
        </div>
        <svg class="chart" viewBox="0 0 760 280" role="img" [attr.aria-label]="'Closing cash interval for ' + ladder.fundName">
          <line [attr.x1]="pad" [attr.x2]="width - pad" [attr.y1]="base" [attr.y2]="base" stroke="#ddd4c3" />
          <polygon [attr.points]="area" fill="rgba(31, 78, 70, 0.16)" />
          <polyline [attr.points]="mid" fill="none" stroke="#1b3c38" stroke-width="2.5" />
          @if (bufferY !== null) {
            <line [attr.x1]="pad" [attr.x2]="width - pad" [attr.y1]="bufferY" [attr.y2]="bufferY" stroke="#8d3418" stroke-dasharray="4 4" />
          }
          @if (idleY !== null) {
            <line [attr.x1]="pad" [attr.x2]="width - pad" [attr.y1]="idleY" [attr.y2]="idleY" stroke="#8a5a12" stroke-dasharray="4 4" />
          }
          @for (point of dots; track point.date) {
            <circle [attr.cx]="point.x" [attr.cy]="point.y" r="4" [attr.fill]="point.color" />
          }
        </svg>
        <p class="note">Solid line is the midpoint. Shaded band is the low to high interval. A rust dash is the buffer and a gold dash is the idle threshold, drawn when they sit inside the chart.</p>
      </div>
      <div class="card">
        <table>
          <thead>
            <tr>
              <th>Date</th>
              <th class="num">Known net</th>
              <th class="num">Forecast net</th>
              <th class="num">Low</th>
              <th class="num">Mid</th>
              <th class="num">High</th>
              <th class="num">Shortfall chance</th>
              <th>Flag</th>
            </tr>
          </thead>
          <tbody>
            @for (day of ladder.days; track day.date) {
              <tr>
                <td>{{ day.date }}</td>
                <td class="num" [class.neg]="day.knownNet < 0">{{ money(day.knownNet) }}</td>
                <td class="num" [class.neg]="day.forecastUncertain < 0">{{ money(day.forecastUncertain) }}</td>
                <td class="num">{{ money(day.closingP10) }}</td>
                <td class="num">{{ money(day.closingP50) }}</td>
                <td class="num">{{ money(day.closingP90) }}</td>
                <td class="num">{{ day.shortfallPercent }}%</td>
                <td>
                  @if (day.flagKind) {
                    <a [routerLink]="['/flags']">{{ day.flagKind }}</a>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class LadderComponent {
  private readonly api = inject(ApiService);
  readonly desk = inject(DeskMeta);
  readonly tour: { title: string; text: string; link: string; fragment?: string }[] = [
    {
      title: '10-day cash ladder',
      text: 'Ten business days of closing cash for three fictional funds. Known settlements stay as figures. The band is the forecast interval.',
      link: '/ladder',
      fragment: 'ladder',
    },
    {
      title: 'ML.NET forecast and bake-off',
      text: 'A naive mean, a ridge model, and ML.NET FastTree, scored walk-forward on MAE, pinball loss, and coverage.',
      link: '/scorecard',
      fragment: 'promotion',
    },
    {
      title: 'Interval coverage',
      text: 'The served band is the residual quantile interval. Split conformal is shown beside it and is used only if it clears the rule.',
      link: '/scorecard',
      fragment: 'intervals',
    },
    {
      title: 'Promotion with a person\'s sign-off',
      text: 'A challenger needs the margin and a name. Metrics alone do not move the pin.',
      link: '/scorecard',
      fragment: 'promotion',
    },
    {
      title: 'Drift monitor',
      text: 'PSI and rolling forecast error by fund and flow, with the retrain band and a refit that cannot take the pin on its own.',
      link: '/drift',
    },
    {
      title: 'Governance log',
      text: 'Drafts, approvals, and model decisions in an append-only hash chain.',
      link: '/log',
    },
    {
      title: 'Explainer scorecard',
      text: 'The template against optional models, on faithfulness, refusals, injection resistance, and latency. Unrun providers stay not run.',
      link: '/eval',
    },
    {
      title: 'Version history',
      text: 'Model and prompt versions with SHA-256 hashes, the eval behind them, and who promoted or rejected each one.',
      link: '/history',
    },
  ];
  funds: Fund[] = [];
  selected = 'harbour';
  ladder: Ladder | null = null;
  error = '';
  readonly money = gbp;
  readonly width = 760;
  readonly height = 280;
  readonly pad = 28;
  readonly base = 250;
  area = '';
  mid = '';
  dots: { x: number; y: number; date: string; color: string }[] = [];
  bufferY: number | null = null;
  idleY: number | null = null;

  constructor() {
    this.api.funds().subscribe({
      next: (funds) => {
        this.funds = funds;
        if (!funds.some((fund) => fund.id === this.selected) && funds[0]) {
          this.selected = funds[0].id;
        }
        this.select(this.selected);
      },
      error: () => (this.error = 'The ladder could not be loaded.'),
    });
  }

  select(id: string) {
    this.selected = id;
    this.api.ladder(id).subscribe({
      next: (ladder) => {
        this.ladder = ladder;
        this.layout(ladder);
      },
      error: () => (this.error = 'The ladder could not be loaded.'),
    });
  }

  private layout(ladder: Ladder) {
    const days = ladder.days;
    const lows = days.map((day) => day.closingP10);
    const highs = days.map((day) => day.closingP90);
    let min = Math.min(...lows);
    let max = Math.max(...highs);
    const span = Math.max(max - min, 1);
    const show = (value: number) => value > min - span * 0.35 && value < max + span * 0.35;
    if (show(ladder.buffer)) {
      min = Math.min(min, ladder.buffer);
      max = Math.max(max, ladder.buffer);
    }
    if (show(ladder.idleThreshold)) {
      min = Math.min(min, ladder.idleThreshold);
      max = Math.max(max, ladder.idleThreshold);
    }
    const ySpan = Math.max(max - min, 1);
    const y = (value: number) => 20 + ((max - value) / ySpan) * (this.base - 28);
    const x = (index: number) => this.pad + (index * (this.width - this.pad * 2)) / Math.max(days.length - 1, 1);
    const top = days.map((day, index) => `${x(index)},${y(day.closingP90)}`);
    const bottom = [...days].reverse().map((day) => `${x(days.indexOf(day))},${y(day.closingP10)}`);
    this.area = [...top, ...bottom].join(' ');
    this.mid = days.map((day, index) => `${x(index)},${y(day.closingP50)}`).join(' ');
    this.dots = days.map((day, index) => ({
      x: x(index),
      y: y(day.closingP50),
      date: day.date,
      color: day.flagKind === 'shortfall' ? '#8d3418' : day.flagKind === 'idle' ? '#8a5a12' : '#1b3c38',
    }));
    this.bufferY = show(ladder.buffer) ? y(ladder.buffer) : null;
    this.idleY = show(ladder.idleThreshold) ? y(ladder.idleThreshold) : null;
  }
}
