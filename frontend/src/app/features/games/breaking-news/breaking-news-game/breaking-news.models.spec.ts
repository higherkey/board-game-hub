import { activeSpeedWindow, broadcastElapsedMs, normalMsAt, sabotageMeterAt, SABOTAGE_METER_MAX, BreakingNewsState } from './breaking-news.models';

/** Just enough state for the clock maths: the lines are a fixed 4 seconds each. */
function state(extra: Partial<BreakingNewsState> = {}): BreakingNewsState {
  const line = { id: 0, segments: [{ text: 'a b c d e f g h i j', spaceBefore: true }], bulletinBy: '' };
  return {
    broadcast: [line, { ...line, id: 1 }, { ...line, id: 2 }],
    msPerWord: 400,
    broadcastGameMs: 12_000,
    speedSegments: [],
    ...extra
  } as unknown as BreakingNewsState;
}

describe('Breaking News clock maths', () => {
  it('moves the script at normal speed outside speed windows', () => {
    expect(normalMsAt(state(), 5_000)).toBe(5_000);
    expect(normalMsAt(state(), -2_000)).toBe(-2_000);
  });

  it('moves the script faster or slower inside a window, then normally again', () => {
    const s = state({ speedSegments: [{ startMs: 1_000, endMs: 11_000, speed: 1.5 }] });
    expect(normalMsAt(s, 1_000)).toBe(1_000);
    expect(normalMsAt(s, 11_000)).toBe(16_000);
    expect(normalMsAt(s, 12_000)).toBe(17_000);
  });

  it('turns the room clock into the script position, with the speed window in play', () => {
    const now = Date.parse('2026-12-02T12:00:10Z');
    const s = state({ speedSegments: [{ startMs: 0, endMs: 10_000, speed: 0.6 }] });
    // 2 s of game time have passed: the room clock has 10 s left, so game time is 12000 - 10000 = 2000.
    const room = { roundEndTime: new Date(now + 10_000).toISOString() };
    expect(broadcastElapsedMs(s, room, now)).toBeCloseTo(1_200, 3);
  });

  it('reports an active speed window only while game time is inside it', () => {
    const s = state({ speedSegments: [{ startMs: 1_000, endMs: 11_000, speed: 1.5 }] });
    expect(activeSpeedWindow(s, 500)).toBeNull();
    expect(activeSpeedWindow(s, 1_000)?.speed).toBe(1.5);
    expect(activeSpeedWindow(s, 11_000)).toBeNull();
  });

  it('refills the shared sabotage meter over time, up to its maximum', () => {
    const at = Date.parse('2026-12-02T12:00:00Z');
    const s = state({ sabotageMeter: 20, sabotageMeterUpdatedAt: new Date(at).toISOString() });
    expect(sabotageMeterAt(s, at + 4_000)).toBe(40);
    expect(sabotageMeterAt(s, at + 60_000)).toBe(SABOTAGE_METER_MAX);
  });
});
