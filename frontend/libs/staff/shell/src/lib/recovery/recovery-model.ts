import { RecoveryCaseResponse } from '@hos/shared/api-client';

/** The case's signals by kind, in the order they first appeared: "SLA breach ×2 · Repeat request". */
export function signalGroups(item: RecoveryCaseResponse): { kind: string; count: number }[] {
  const counts = new Map<string, number>();
  for (const signal of item.signals) {
    counts.set(signal.kind, (counts.get(signal.kind) ?? 0) + 1);
  }
  return [...counts.entries()].map(([kind, count]) => ({ kind, count }));
}
