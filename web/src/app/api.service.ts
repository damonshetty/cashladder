import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { ActionItem, DriftPage, ExplainerEval, Flag, Fund, HistoryPage, Ladder, LogEntry, Meta, Scorecard } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  meta() {
    return this.http.get<Meta>('/api/meta');
  }

  funds() {
    return this.http.get<Fund[]>('/api/funds');
  }

  ladder(fundId: string) {
    return this.http.get<Ladder>(`/api/ladder/${fundId}`);
  }

  flags() {
    return this.http.get<Flag[]>('/api/flags');
  }

  flag(id: string) {
    return this.http.get<Flag>(`/api/flags/${id}`);
  }

  actions() {
    return this.http.get<ActionItem[]>('/api/actions');
  }

  decide(id: string, approve: boolean, actor: string, note: string) {
    const path = approve ? 'approve' : 'reject';
    return this.http.post<ActionItem>(`/api/actions/${id}/${path}`, { actor, note });
  }

  scorecard() {
    return this.http.get<Scorecard>('/api/scorecard');
  }

  signOff(challenger: string, actor: string, note: string) {
    return this.http.post(`/api/promotions/${challenger}/signoff`, { actor, note });
  }

  signOffInterval(model: string, actor: string, note: string) {
    return this.http.post(`/api/intervals/${model}/signoff`, { actor, note });
  }

  retrain(actor: string, signOff: boolean) {
    return this.http.post<{
      outcome: string;
      reason: string;
      challengerMae: number;
      incumbentMae: number;
      maeImprovement: number;
      marginMet: boolean;
      pinReplaced: boolean;
    }>('/api/retrain', { actor, signOff });
  }

  governance() {
    return this.http.get<{ intact: boolean; error: string | null; entries: LogEntry[] }>('/api/governance');
  }

  drift() {
    return this.http.get<DriftPage>('/api/drift');
  }

  explainerEval() {
    return this.http.get<ExplainerEval>('/api/explainer-eval');
  }

  runExplainerEval() {
    return this.http.post<ExplainerEval>('/api/explainer-eval/run', {});
  }

  signOffExplainer(providerId: string, actor: string, note: string) {
    return this.http.post(`/api/explainer-eval/signoff`, { actor, note, providerId });
  }

  history() {
    return this.http.get<HistoryPage>('/api/history');
  }

  doc(name: 'model-card' | 'risk-register') {
    return this.http.get<{ title: string; html: string }>(`/api/docs/${name}`);
  }
}
