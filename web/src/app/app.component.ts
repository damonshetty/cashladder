import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { DeskMeta } from './desk-meta';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="app">
      <aside class="rail">
        <div>
          <div class="brand">{{ desk.meta()?.name || 'Desk' }}</div>
          <p class="tag">{{ desk.meta()?.tagline }}</p>
        </div>
        <nav class="nav">
          <a routerLink="/ladder" routerLinkActive="active">Ladder</a>
          <a routerLink="/flags" routerLinkActive="active">Flags</a>
          <a routerLink="/queue" routerLinkActive="active">Approval queue</a>
          <a routerLink="/scorecard" routerLinkActive="active">Scorecard</a>
          <a routerLink="/drift" routerLinkActive="active">Drift</a>
          <a routerLink="/eval" routerLinkActive="active">Explainer eval</a>
          <a routerLink="/comparison" routerLinkActive="active">Model comparison</a>
          <a routerLink="/history" routerLinkActive="active">Version history</a>
          <a routerLink="/log" routerLinkActive="active">Governance log</a>
          <a routerLink="/about" routerLinkActive="active">About</a>
        </nav>
        <p class="fine">
          As of {{ desk.meta()?.asOf }}<br />
          Explainer {{ desk.meta()?.explainer }}<br />
          Pin {{ desk.meta()?.modelName }}<br />
          Proposal {{ desk.meta()?.proposal }}
        </p>
      </aside>
      <main class="main">
        <div class="banner">{{ desk.meta()?.disclaimer }}</div>
        <router-outlet />
      </main>
    </div>
  `,
})
export class AppComponent {
  readonly desk = inject(DeskMeta);
}
