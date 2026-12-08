import { NgClass } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';
import { LogEntry } from './models';

@Component({
  selector: 'app-log',
  standalone: true,
  imports: [NgClass],
  template: `
    <h1>Governance log</h1>
    <p class="sub">Append-only. Updates and deletes are rejected by the database, and each row hashes the previous row.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @if (intact !== null) {
      <p><span class="pill" [ngClass]="intact ? 'approved' : 'rejected'">{{ intact ? 'chain intact' : 'chain broken' }}</span></p>
    }
    <div class="card">
      <table>
        <thead><tr><th>#</th><th>When</th><th>Event</th><th>Actor</th><th>Hash</th></tr></thead>
        <tbody>
          @for (entry of entries; track entry.seq) {
            <tr>
              <td>{{ entry.seq }}</td>
              <td>{{ entry.occurredAt }}</td>
              <td>{{ entry.eventType }}</td>
              <td>{{ entry.actor }}</td>
              <td class="hash">{{ entry.rowHash.slice(0, 12) }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class LogComponent {
  private readonly api = inject(ApiService);
  entries: LogEntry[] = [];
  intact: boolean | null = null;
  error = '';

  constructor() {
    this.api.governance().subscribe({
      next: (page) => {
        this.entries = page.entries;
        this.intact = page.intact;
      },
      error: () => (this.error = 'The log could not be loaded.'),
    });
  }
}
