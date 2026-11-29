/**
 * The server's clock, as this device sees it (#272).
 * Round times come from the server, so countdowns compare them with serverNow(), not Date.now().
 * A phone whose clock is a minute off then still shows the right time left.
 */
let offsetMs = 0;

/** Milliseconds since the epoch on the server's clock, estimated from this device's clock. */
export function serverNow(): number {
    return Date.now() + offsetMs;
}

/** How far the server's clock is ahead of this device's, in milliseconds. */
export function serverClockOffset(): number {
    return offsetMs;
}

export interface ServerTimeSample { serverMs: number; sentAtMs: number; receivedAtMs: number; }

/**
 * Sets the offset from round trips to the server. The sample with the shortest round trip is the most
 * accurate, and the server's reading is taken to be from halfway through it.
 * Samples that are not numbers or that ran backwards are ignored; with none left the offset stays as it was.
 */
export function applyServerTimeSamples(samples: ServerTimeSample[]): void {
    let best: ServerTimeSample | undefined;
    for (const s of samples) {
        const rtt = s.receivedAtMs - s.sentAtMs;
        if (![s.serverMs, s.sentAtMs, s.receivedAtMs].every(Number.isFinite) || rtt < 0) continue;
        if (!best || rtt < best.receivedAtMs - best.sentAtMs) best = s;
    }
    if (best) offsetMs = Math.round(best.serverMs - (best.sentAtMs + best.receivedAtMs) / 2);
}

/** Asks the server for its time a few times and applies the result. Errors leave the offset as it was. */
export async function syncServerClock(getServerTime: () => Promise<number>, attempts = 3): Promise<void> {
    const samples: ServerTimeSample[] = [];
    for (let i = 0; i < attempts; i++) {
        const sentAtMs = Date.now();
        try {
            const serverMs = Number(await getServerTime());
            samples.push({ serverMs, sentAtMs, receivedAtMs: Date.now() });
        } catch {
            return applyServerTimeSamples(samples);
        }
    }
    applyServerTimeSamples(samples);
}

/** Test hook: forget any measured offset. */
export function resetServerClock(): void {
    offsetMs = 0;
}
