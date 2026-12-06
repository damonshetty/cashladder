import { NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from './api.service';
import { Flag, gbpExact } from './models';

@Component({
  selector: 'app-flag-detail',
  standalone: true,
  imports: [RouterLink, NgClass],
  template: `
    <p><a routerLink="/flags">Back to flags</a></p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (flag) {
      <div class="row" style="justify-content: space-between">
        <h1>{{ flag.fundName }}</h1>
        <span class="pill" [ngClass]="flag.kind">{{ flag.kind }}</span>
      </div>
      <p class="sub">{{ flag.valueDate }} · status {{ flag.status }} · explainer {{ flag.explainerProvider }} {{ flag.explainerVersion }}</p>
      <div class="grid two">
        <article class="card">
          <h2>Why it flagged</h2>
          <p>{{ flag.explanation }}</p>
        </article>
        <article class="card">
          <h2>{{ flag.actionKind === 'fund' ? 'Request funding' : 'Sweep' }}</h2>
          <p>{{ money(flag.actionAmount) }}</p>
          <p class="note">This draft does not move cash. Approving it only writes the governance log.</p>
          <label for="actor">Your name</label>
          <input id="actor" [value]="actor" (input)="actor = asInput($event)" />
          <label for="note" style="margin-top: 8px">Note</label>
          <textarea id="note" [value]="note" (input)="note = asInput($event)"></textarea>
          <div class="row" style="margin-top: 10px">
            <button class="btn primary" [disabled]="flag.status !== 'pending'" (click)="decide(true)">Approve</button>
            <button class="btn danger" [disabled]="flag.status !== 'pending'" (click)="decide(false)">Reject</button>
          </div>
          @if (message) { <p class="note">{{ message }}</p> }
        </article>
      </div>
      <div class="card" style="margin-top: 12px">
        <h2>Cited flows</h2>
        <table>
          <thead>
            <tr><th>Id</th><th>Type</th><th>Value date</th><th class="num">Amount</th><th>Narrative</th></tr>
          </thead>
          <tbody>
            @for (flow of flag.context.citations; track flow.id) {
              <tr>
                <td class="hash">{{ flow.id }}</td>
                <td>{{ flow.type }}</td>
                <td>{{ flow.valueDate }}</td>
                <td class="num" [class.neg]="flow.amount < 0">{{ money(flow.amount) }}</td>
                <td>{{ flow.narrative }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5">No known flow is booked on this path.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="card" style="margin-top: 12px">
        <h2>Linear attribution of uncertain cash</h2>
        <p class="note">These terms come from the ridge fit on the same features. They are not the production model's closing cash.</p>
        <table>
          <thead><tr><th>Term</th><th class="num">Contribution</th></tr></thead>
          <tbody>
            @for (driver of topDrivers; track driver.name) {
              <tr>
                <td>{{ driver.name }}</td>
                <td class="num" [class.neg]="driver.value < 0">{{ money(driver.value) }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class FlagDetailComponent {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  flag: Flag | null = null;
  error = '';
  message = '';
  actor = '';
  note = '';
  readonly money = gbpExact;

  constructor() {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.error = 'Missing flag.';
      return;
    }
    this.api.flag(id).subscribe({
      next: (flag) => (this.flag = flag),
      error: () => (this.error = 'That flag could not be loaded.'),
    });
  }

  get topDrivers() {
    return [...(this.flag?.context.drivers ?? [])]
      .filter((driver) => driver.name === 'intercept' || driver.raw !== 0)
      .sort((a, b) => Math.abs(b.value) - Math.abs(a.value))
      .slice(0, 6);
  }

  asInput(event: Event) {
    return (event.target as HTMLInputElement | HTMLTextAreaElement).value;
  }

  decide(approve: boolean) {
    if (!this.flag || !this.actor.trim()) {
      this.message = 'Enter your name before you decide.';
      return;
    }
    this.api.decide(this.flag.actionId, approve, this.actor.trim(), this.note.trim()).subscribe({
      next: (action) => {
        if (this.flag) {
          this.flag = { ...this.flag, status: action.status };
        }
        this.message = approve ? 'Approved. The log has the new row.' : 'Rejected. The log has the new row.';
      },
      error: () => (this.message = 'The decision was not recorded.'),
    });
  }
}
