import { applyServerTimeSamples, resetServerClock, serverClockOffset, serverNow, syncServerClock } from './server-clock';

describe('server clock', () => {
    afterEach(() => resetServerClock());

    it('reads the device clock until a sample arrives', () => {
        const before = Date.now();
        const now = serverNow();
        expect(now).toBeGreaterThanOrEqual(before);
        expect(serverClockOffset()).toBe(0);
    });

    it('takes the server reading from halfway through the shortest round trip', () => {
        applyServerTimeSamples([
            { sentAtMs: 1000, receivedAtMs: 1400, serverMs: 61000 },  // slow trip, ignored
            { sentAtMs: 2000, receivedAtMs: 2100, serverMs: 62050 }   // device is 60 s behind
        ]);
        expect(serverClockOffset()).toBe(60000);
    });

    it('handles a device clock that runs ahead of the server', () => {
        applyServerTimeSamples([{ sentAtMs: 90000, receivedAtMs: 90020, serverMs: 30010 }]);
        expect(serverClockOffset()).toBe(-60000);
        expect(Math.abs(serverNow() - (Date.now() - 60000))).toBeLessThan(50);
    });

    it('ignores samples that ran backwards or are not numbers', () => {
        applyServerTimeSamples([{ sentAtMs: 5000, receivedAtMs: 4000, serverMs: 1 }, { sentAtMs: 1, receivedAtMs: 2, serverMs: Number.NaN }]);
        expect(serverClockOffset()).toBe(0);
    });

    it('syncs from the server and keeps the old offset when the call fails', async () => {
        await syncServerClock(() => Promise.resolve(Date.now() + 45000));
        expect(Math.abs(serverClockOffset() - 45000)).toBeLessThan(200);

        await syncServerClock(() => Promise.reject(new Error('no such method')));
        expect(Math.abs(serverClockOffset() - 45000)).toBeLessThan(200);
    });
});
