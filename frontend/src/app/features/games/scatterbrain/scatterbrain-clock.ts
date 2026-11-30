import type { Room } from '../../../services/signalr.service';

const ANSWER_GRACE_MS = 5_000;

export function scatterbrainClock(room: Room | undefined, now: number) {
    const deadline = Date.parse(room?.roundEndTime ?? '');
    if (room?.isPaused) return { phase: 'paused', seconds: 0 } as const;
    if (!Number.isFinite(deadline)) return { phase: 'writing', seconds: 0 } as const;
    if (now < deadline) return { phase: 'writing', seconds: Math.ceil((deadline - now) / 1000) } as const;
    const remaining = Math.ceil((deadline + ANSWER_GRACE_MS - now) / 1000);
    if (remaining > 0) return { phase: 'grace', seconds: remaining } as const;
    return { phase: 'closed', seconds: 0 } as const;
}
