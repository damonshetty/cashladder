import { Component, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService } from './api.service';
import { Flag, gbp } from './models';

@Component({
  selector: 'app-flags',
  standalone: true,
  imports: [RouterLink, NgClass],
  template: `
    <h1>Flags</h1>
    <p class="sub">A shortfall is the low end of the interval under the buffer. Idle cash is the midpoint over the sweep threshold. Open a flag to see the flows it cites.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    <div class="grid">
      @for (flag of flags; track flag.id) {
        <a class="card" [routerLink]="['/flags', flag.id]" style="text-decoration: none; color: inherit">
          <div class="row" style="justify-content: space-between">
            <strong>{{ flag.fundName }}</strong>
            <span class="pill" [ngClass]="flag.kind">{{ flag.kind }}</span>
          </div>
          <p>{{ flag.summary }}</p>
          <p class="note">{{ flag.valueDate }} · {{ flag.actionKind === 'fund' ? 'Request funding' : 'Sweep' }} {{ money(flag.actionAmount) }} · {{ flag.status }}</p>
        </a>
      } @empty {
        <p class="note">No flags on this cut-off.</p>
      }
    </div>
  `,
})
export class FlagsComponent {
  private readonly api = inject(ApiService);
  flags: Flag[] = [];
  error = '';
  readonly money = gbp;

  constructor() {
    this.api.flags().subscribe({
      next: (flags) => (this.flags = flags),
      error: () => (this.error = 'Flags could not be loaded.'),
    });
  }
}
