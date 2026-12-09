import { Component, inject } from '@angular/core';
import { ApiService } from './api.service';

@Component({
  selector: 'app-about',
  standalone: true,
  template: `
    <h1>About</h1>
    <p class="sub">The model card and the risk register, the same text as the docs in the repository.</p>
    @if (error) { <p class="error">{{ error }}</p> }
    @for (doc of docs; track doc.title) {
      <article class="card doc" style="margin-bottom: 12px">
        <div [innerHTML]="doc.html"></div>
      </article>
    }
  `,
})
export class AboutComponent {
  private readonly api = inject(ApiService);
  docs: { title: string; html: string }[] = [];
  error = '';

  constructor() {
    this.api.doc('model-card').subscribe({
      next: (card) => {
        this.docs = [card];
        this.api.doc('risk-register').subscribe({
          next: (risk) => (this.docs = [card, risk]),
          error: () => (this.error = 'The documents could not be loaded.'),
        });
      },
      error: () => (this.error = 'The documents could not be loaded.'),
    });
  }
}
