import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import {
  Api,
  cancelConciergeProposal,
  confirmConciergeProposal,
  ConversationResponse,
  getMyConversation,
  sendConciergeMessage,
  setMyConsent,
} from '@hos/shared/api-client';
import { idempotent } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';

/** Realtime hint to the guest's stay group (task 4.8): an approval or an outcome changed the chat; reload it. */
export const CONCIERGE_CHANGED = 'concierge.chat-changed';

/** What happened to the guest's last action, in the guest's terms. */
export type ChatProblem = 'failed' | 'expired' | 'closed' | 'off' | null;

/**
 * The guest's chat with the concierge (task 4.8, ADR-0033): the conversation from the API (the source of truth), the
 * message being answered (a typing indicator, no streaming in v0.3), the opt-in for AI processing and the confirmation
 * of a suggestion — one Idempotency-Key per tap, so a retry of the same tap acts once (A4).
 */
@Injectable({ providedIn: 'root' })
export class GuestConciergeStore {
  private readonly api = inject(Api);
  private readonly realtime = inject(RealtimeConnection);
  private readonly conversationSignal = signal<ConversationResponse | null>(null);
  private readonly pendingSignal = signal<string | null>(null);
  private readonly problemSignal = signal<ChatProblem>(null);
  private readonly loadFailedSignal = signal(false);
  private readonly declinedSignal = signal(false);
  private readonly keys = new Map<string, string>();
  private listening = false;

  readonly conversation = this.conversationSignal.asReadonly();
  /** The guest's message while the concierge thinks (shown at once, with the typing indicator). */
  readonly pending = this.pendingSignal.asReadonly();
  readonly problem = this.problemSignal.asReadonly();
  readonly loadFailed = this.loadFailedSignal.asReadonly();
  /** The guest chose "No thanks" on the opt-in card: the chat stays closed, "write to reception" stays open. */
  readonly declined = this.declinedSignal.asReadonly();
  readonly typing = computed(() => this.pendingSignal() !== null);

  async start(): Promise<void> {
    if (!this.listening) {
      this.listening = true;
      this.realtime.onMessage(CONCIERGE_CHANGED, () => void this.load());
      this.realtime.onReconnected(() => void this.load());
      void this.realtime.start();
    }
    await this.load();
  }

  async load(): Promise<void> {
    try {
      this.conversationSignal.set(await this.api.invoke(getMyConversation));
      this.loadFailedSignal.set(false);
    } catch {
      this.loadFailedSignal.set(true);
    }
  }

  async send(text: string, language: string): Promise<void> {
    const message = text.trim();
    if (!message || this.pendingSignal() !== null) {
      return;
    }
    this.problemSignal.set(null);
    this.pendingSignal.set(message);
    try {
      this.conversationSignal.set(await this.api.invoke(sendConciergeMessage, { body: { text: message, language } }));
    } catch (error) {
      this.problemSignal.set(code(error) === 'concierge.chat_off' ? 'off' : 'failed');
    } finally {
      this.pendingSignal.set(null);
    }
  }

  /** The guest's tap on Confirm (A3). */
  async confirm(id: string): Promise<void> {
    const key = this.keys.get(id) ?? crypto.randomUUID();
    this.keys.set(id, key);
    await this.decide(() => this.api.invoke(confirmConciergeProposal, { id }, idempotent(key)));
  }

  async cancel(id: string): Promise<void> {
    await this.decide(() => this.api.invoke(cancelConciergeProposal, { id }));
  }

  /** "Allow": the AiProcessing consent, given by the guest (opt-in, GU4). */
  async allow(): Promise<void> {
    this.declinedSignal.set(false);
    try {
      await this.api.invoke(setMyConsent, { body: { type: 'AiProcessing', granted: true } });
      await this.load();
    } catch {
      this.problemSignal.set('failed');
    }
  }

  decline(): void {
    this.declinedSignal.set(true);
  }

  private async decide(call: () => Promise<ConversationResponse>): Promise<void> {
    this.problemSignal.set(null);
    try {
      this.conversationSignal.set(await call());
    } catch (error) {
      const problem = code(error);
      this.problemSignal.set(
        problem === 'concierge.proposal_expired'
          ? 'expired'
          : problem === 'concierge.proposal_closed'
            ? 'closed'
            : 'failed',
      );
      await this.load();
    }
  }
}

function code(error: unknown): string | null {
  return error instanceof HttpErrorResponse && typeof error.error?.code === 'string' ? error.error.code : null;
}
