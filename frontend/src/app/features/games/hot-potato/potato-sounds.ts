/**
 * Hot Potato's sounds, made on the fly with Web Audio so the game ships no audio files.
 * Sound is what tells a player who can't read yet that the potato is coming, so it is on unless muted.
 * Browsers only allow audio after a tap; unlock() is called from every tap in the game.
 */
export class PotatoSounds {
  static readonly STORAGE_KEY = 'bgh_hot_potato_muted';
  muted = false;
  private context: AudioContext | null = null;

  constructor(private readonly storage: Pick<Storage, 'getItem' | 'setItem'> | null = PotatoSounds.localStorageOrNull()) {
    try {
      this.muted = this.storage?.getItem(PotatoSounds.STORAGE_KEY) === '1';
    } catch {
      this.muted = false;
    }
  }

  toggleMute(): boolean {
    this.muted = !this.muted;
    try {
      this.storage?.setItem(PotatoSounds.STORAGE_KEY, this.muted ? '1' : '0');
    } catch {
      // Private windows can refuse storage; the toggle still works for this visit.
    }
    return this.muted;
  }

  unlock(): void {
    const context = this.audio();
    if (context?.state === 'suspended') void context.resume().catch(() => undefined);
  }

  /** A short tick. Hotter potatoes tick higher. */
  tick(heat: number): void {
    this.tone(520 + heat * 140, 0.05, 'square', 0.04);
  }

  /** A springy rising note when the potato lands on you. */
  catch(): void {
    this.tone(300, 0.18, 'triangle', 0.12, 700);
  }

  /** A soft whoosh when you throw it. */
  toss(): void {
    this.tone(700, 0.14, 'sine', 0.08, 250);
  }

  /** A burst of noise: the pop. */
  pop(): void {
    const context = this.ready();
    if (!context) return;
    try {
      const length = Math.floor(context.sampleRate * 0.35);
      const buffer = context.createBuffer(1, length, context.sampleRate);
      const data = buffer.getChannelData(0);
      for (let i = 0; i < length; i++) data[i] = (Math.random() * 2 - 1) * (1 - i / length) ** 2;
      const source = context.createBufferSource();
      const gain = context.createGain();
      gain.gain.value = 0.5;
      source.buffer = buffer;
      source.connect(gain).connect(context.destination);
      source.start();
    } catch {
      // Sound is a nice extra; never let it break the game.
    }
  }

  private tone(from: number, seconds: number, type: OscillatorType, volume: number, to = from): void {
    const context = this.ready();
    if (!context) return;
    try {
      const now = context.currentTime;
      const oscillator = context.createOscillator();
      const gain = context.createGain();
      oscillator.type = type;
      oscillator.frequency.setValueAtTime(from, now);
      oscillator.frequency.exponentialRampToValueAtTime(to, now + seconds);
      gain.gain.setValueAtTime(volume, now);
      gain.gain.exponentialRampToValueAtTime(0.0001, now + seconds);
      oscillator.connect(gain).connect(context.destination);
      oscillator.start(now);
      oscillator.stop(now + seconds);
    } catch {
      // Sound is a nice extra; never let it break the game.
    }
  }

  private ready(): AudioContext | null {
    if (this.muted) return null;
    const context = this.audio();
    return context?.state === 'running' ? context : null;
  }

  private audio(): AudioContext | null {
    if (this.context) return this.context;
    try {
      const Ctor = globalThis.AudioContext ?? (globalThis as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
      this.context = Ctor ? new Ctor() : null;
    } catch {
      this.context = null;
    }
    return this.context;
  }

  close(): void {
    void this.context?.close().catch(() => undefined);
    this.context = null;
  }

  private static localStorageOrNull(): Storage | null {
    try {
      return typeof localStorage === 'undefined' ? null : localStorage;
    } catch {
      return null;
    }
  }
}
