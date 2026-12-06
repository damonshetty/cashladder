import { NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from './api.service';
import { ActionItem, gbp } from './models';

@Component({
  selector: 'app-queue',
  standalone: true,
  imports: [RouterLink, NgClass],
  template: `
    <h1>Approval queue</h1>
    <p class="sub">Funding and sweep drafts wait here. Approve and reject both append to the governance log. Neither one sends cash.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    <div class="card" style="margin-bottom: 12px">
      <label for="actor">Your name</label>
      <input id="actor" [value]="actor" (input)="actor = asInput($event)" />
    </div>
    <div class="card">
      <table>
        <thead>
          <tr>
            <th>Fund</th><th>Action</th><th>Date</th><th class="num">Amount</th><th>Status</th><th></th>
          </tr>
        </thead>
        <tbody>
          @for (item of actions; track item.id) {
            <tr>
              <td><a [routerLink]="['/flags', item.flagId]">{{ item.fundName }}</a></td>
              <td>{{ item.kind === 'fund' ? 'Request funding' : 'Sweep' }}</td>
              <td>{{ item.valueDate }}</td>
              <td class="num">{{ money(item.amount) }}</td>
              <td><span class="pill" [ngClass]="item.status">{{ item.status }}</span></td>
              <td>
                @if (item.status === 'pending') {
                  <button class="btn primary" (click)="decide(item, true)">Approve</button>
                  <button class="btn danger" (click)="decide(item, false)">Reject</button>
                } @else {
                  <span class="note">{{ item.actor }}</span>
                }
              </td>
            </tr>
          }
        </tbody>
      </table>
      @if (message) { <p class="note">{{ message }}</p> }
    </div>
  `,
})
export class QueueComponent {
  private readonly api = inject(ApiService);
  actions: ActionItem[] = [];
  actor = '';
  error = '';
  message = '';
  readonly money = gbp;

  constructor() {
    this.reload();
  }

  asInput(event: Event) {
    return (event.target as HTMLInputElement).value;
  }

  decide(item: ActionItem, approve: boolean) {
    if (!this.actor.trim()) {
      this.message = 'Enter your name before you decide.';
      return;
    }
    this.api.decide(item.id, approve, this.actor.trim(), '').subscribe({
      next: () => {
        this.message = approve ? 'Approved.' : 'Rejected.';
        this.reload();
      },
      error: () => (this.message = 'The decision was not recorded.'),
    });
  }

  private reload() {
    this.api.actions().subscribe({
      next: (actions) => (this.actions = actions),
      error: () => (this.error = 'The queue could not be loaded.'),
    });
  }
}
