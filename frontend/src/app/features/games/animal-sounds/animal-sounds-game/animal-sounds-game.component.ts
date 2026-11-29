import { Component, Input, inject, ChangeDetectionStrategy, OnChanges, OnInit, TemplateRef, ViewChild, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { SignalRService } from '../../../../services/signalr.service';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';
import { AnimalSoundsRulesComponent } from '../animal-sounds-rules/animal-sounds-rules.component';
import { AnimalCard, AnimalSoundsLevel, AnimalSoundsRoom, AnimalSoundsState, barnPercent, guessersOf } from '../animal-sounds.models';

/**
 * Animal Sounds on both kinds of device. A Table shows the barn, whose turn it is, the twist and the reveal.
 * A phone is the noisemaker's secret card on their turn, and a picture grid sized to the player otherwise.
 */
@Component({
  selector: 'app-animal-sounds-game',
  standalone: true,
  imports: [CommonModule, TableauRingComponent, AnimalSoundsRulesComponent],
  templateUrl: './animal-sounds-game.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./animal-sounds-game.component.scss']
})
export class AnimalSoundsGameComponent implements OnInit, OnChanges {
  @Input() room?: AnimalSoundsRoom;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  private readonly signalr = inject(SignalRService);
  private readonly chrome = inject(GameChromeService);
  private readonly cdr = inject(ChangeDetectorRef);

  rematchPending = false;

  get state(): AnimalSoundsState | undefined { return this.room?.gameData; }
  get phase() { return this.state?.phase; }
  get isNoisemaker(): boolean { return !this.isScreen && !!this.state && this.state.noisemakerId === this.myConnectionId; }
  get level(): AnimalSoundsLevel { return this.state?.levels?.[this.myConnectionId] ?? 'Big'; }
  get myOptions(): AnimalCard[] { return this.state?.options?.[this.myConnectionId] ?? []; }
  get myGuess(): string | undefined { return this.state?.guesses?.[this.myConnectionId]; }
  get barnPercent(): number { return barnPercent(this.state); }
  get isLastTurn(): boolean { return !!this.state && this.state.turnIndex + 1 >= this.state.totalTurns; }
  /** The noisemaker, the host and a Table move the game along. */
  get canRunTurn(): boolean { return this.isNoisemaker || this.isHost || this.isScreen; }
  get canSwap(): boolean {
    return this.isNoisemaker && this.phase === 'Performing' && !this.state?.swapUsed && this.tappedCount === 0;
  }
  get gotItRight(): boolean { return !!this.state?.lastCorrect?.includes(this.myConnectionId); }
  get myTurnPoints(): number { return this.state?.lastPoints?.[this.myConnectionId] ?? 0; }

  get tappedCount(): number { return Object.keys(this.state?.guesses ?? {}).length; }
  get guesserCount(): number { return guessersOf(this.room).length; }

  name(id: string | undefined): string {
    return this.room?.players.find(p => p.connectionId === id)?.name || 'Someone';
  }

  get noisemakerName(): string { return this.name(this.state?.noisemakerId); }

  get correctNames(): string { return (this.state?.lastCorrect ?? []).map(id => this.name(id)).join(', '); }

  get status(): string {
    const state = this.state;
    if (!state) return 'Getting the animals ready…';
    if (this.room?.isPaused) return 'Game paused';
    if (state.phase === 'GameOver') return state.barnFull ? 'The barn is full! Everyone wins!' : 'That’s all the animals!';
    if (state.phase === 'Reveal') return `It was a ${state.animal?.name ?? 'mystery'}!`;
    return this.isNoisemaker ? 'Your turn to make the noise!' : `${this.noisemakerName} is making a noise`;
  }

  get progress(): string {
    const state = this.state;
    if (!state || state.phase === 'GameOver') return '';
    return `Animal ${state.turnIndex + 1} of ${state.totalTurns}`;
  }

  get entries(): TableauEntry[] {
    return (this.room?.players ?? []).filter(p => !p.isScreen).map(p => ({
      id: p.connectionId, name: p.name, score: p.score ?? 0,
      active: this.phase !== 'GameOver' && p.connectionId === this.state?.noisemakerId, isMe: p.connectionId === this.myConnectionId
    }));
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
  }

  ngOnChanges(): void {
    if (this.phase !== 'GameOver') this.rematchPending = false;
    this.chrome.publish({ status: this.status, progress: this.progress, scores: this.entries, ended: this.phase === 'GameOver' });
  }

  private get canAct(): boolean {
    return this.room?.state === 'Playing' && !this.room?.isPaused && !!this.state;
  }

  setLevel(level: AnimalSoundsLevel): void {
    if (this.isScreen || !this.canAct || (level === this.level && this.myOptions.length > 0)) return;
    this.signalr.sendGameAction('SET_LEVEL', { level });
  }

  guess(animal: AnimalCard): void {
    if (this.isScreen || this.isNoisemaker || !this.canAct || this.phase !== 'Performing' || this.myGuess) return;
    this.signalr.sendGameAction('GUESS', { animalId: animal.id });
  }

  swap(): void {
    if (!this.canSwap || !this.canAct) return;
    this.signalr.sendGameAction('SWAP', {});
  }

  reveal(): void {
    if (!this.canRunTurn || !this.canAct || this.phase !== 'Performing') return;
    this.signalr.sendGameAction('REVEAL', {});
  }

  next(): void {
    if (!this.canRunTurn || !this.canAct || this.phase !== 'Reveal') return;
    this.signalr.sendGameAction('NEXT', {});
  }

  playAgain(): void {
    if (!this.isHost || this.rematchPending || this.phase !== 'GameOver') return;
    this.rematchPending = true;
    this.signalr.playAgain().catch(() => {
      this.rematchPending = false;
      this.cdr.markForCheck();
    });
  }
}
