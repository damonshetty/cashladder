import { Injectable, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { Meta } from './models';

@Injectable({ providedIn: 'root' })
export class DeskMeta {
  private readonly api = inject(ApiService);
  readonly meta = signal<Meta | null>(null);

  constructor() {
    this.refresh();
  }

  refresh() {
    this.api.meta().subscribe((meta) => {
      this.meta.set(meta);
      document.title = meta.name;
    });
  }
}
