import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ApiService } from './api.service';
import { Meta } from './models';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="app">
      <aside class="rail">
        <div>
          <div class="brand">{{ meta?.name || 'Desk' }}</div>
          <p class="tag">{{ meta?.tagline }}</p>
        </div>
        <nav class="nav">
          <a routerLink="/ladder" routerLinkActive="active">Ladder</a>
          <a routerLink="/flags" routerLinkActive="active">Flags</a>
          <a routerLink="/queue" routerLinkActive="active">Approval queue</a>
          <a routerLink="/scorecard" routerLinkActive="active">Scorecard</a>
          <a routerLink="/log" routerLinkActive="active">Governance log</a>
        </nav>
        <p class="fine">
          As of {{ meta?.asOf }}<br />
          Explainer {{ meta?.explainer }}<br />
          Champion {{ meta?.modelName }}
        </p>
      </aside>
      <main class="main">
        <div class="banner">{{ meta?.disclaimer }}</div>
        <router-outlet />
      </main>
    </div>
  `,
})
export class AppComponent {
  private readonly api = inject(ApiService);
  meta: Meta | null = null;

  constructor() {
    this.api.meta().subscribe((meta) => {
      this.meta = meta;
      document.title = meta.name;
    });
  }
}
