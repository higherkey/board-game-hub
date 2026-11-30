import { ChangeDetectionStrategy, ChangeDetectorRef, Component, inject, Input, OnChanges, OnInit, TemplateRef, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import {
  clueProblem, MAX_CLUE_LENGTH, MAX_CLUE_NUMBER, membersOf, NomDeCodeCard, NomDeCodeState, NomDeCodeTeam,
  other, setupProblem, spymasterOf, TeamMember
} from '../nom-de-code.models';

type Role = 'viewer' | 'spymaster' | 'agent' | 'none';

/** The server sends isConnected on every player; treat a missing flag as connected. */
const isConnected = (player: object): boolean => (player as { isConnected?: boolean }).isConnected !== false;

/**
 * Nom de Code on both devices. The Table shows the grid big for the room to argue over.
 * A spymaster's Hand shows the key and the clue box; an agent's Hand is the grid to point at and guess.
 * Without a Table, every Hand shows the grid, so the game plays on phones alone.
 */
@Component({
  selector: 'app-nom-de-code-game',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './nom-de-code-game.component.html',
  styleUrl: './nom-de-code-game.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class NomDeCodeGameComponent implements OnInit, OnChanges {
  private readonly chrome = inject(GameChromeService);
  private readonly signalR = inject(SignalRService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isCreator = false;
  @Input() isScreen = false;
  @Input() isTable = false;
  @Input() isHand = true;

  readonly teams: NomDeCodeTeam[] = ['Red', 'Blue'];
  readonly clueNumbers = Array.from({ length: MAX_CLUE_NUMBER }, (_, i) => i + 1);
  readonly maxClueLength = MAX_CLUE_LENGTH;
  clueWord = '';
  clueNumber = 1;
  sending = false;
  red: TeamMember[] = [];
  blue: TeamMember[] = [];
  private lastTeamTurn: string | null = null;

  get state(): NomDeCodeState | null { return this.room?.gameData as NomDeCodeState ?? null; }
  get isViewer(): boolean { return this.isScreen || this.isTable; }
  get myTeam(): NomDeCodeTeam | null { return this.state?.teams[this.myConnectionId] ?? null; }
  get amSpymaster(): boolean {
    const game = this.state;
    return !!game && !!this.myTeam && spymasterOf(game, this.myTeam) === this.myConnectionId;
  }
  get role(): Role {
    if (this.isViewer) return 'viewer';
    if (!this.myTeam) return 'none';
    return this.amSpymaster ? 'spymaster' : 'agent';
  }
  /** Spymasters see the key; everyone sees it once the game is over. */
  get showKey(): boolean { return this.role === 'spymaster' || this.state?.phase === 'GameOver'; }
  get myTurn(): boolean { return !!this.myTeam && this.state?.currentTeam === this.myTeam; }
  get canGiveClue(): boolean { return this.state?.phase === 'ClueGiving' && this.myTurn && this.amSpymaster && this.isLive; }
  /** Agents on the active team guess; a spymaster with no teammates left may guess too, as on the server. */
  get canGuess(): boolean {
    const game = this.state;
    if (!game || game.phase !== 'Guessing' || !this.myTurn || !this.isLive || this.isViewer) return false;
    if (!this.amSpymaster) return true;
    return !this.room.players.some(p => p.connectionId !== this.myConnectionId && isConnected(p) && !p.isScreen && game.teams[p.connectionId] === this.myTeam);
  }
  get isLive(): boolean { return this.room?.state === 'Playing' && !this.room?.isPaused; }
  get myPointer(): number | null { return this.state?.pointers[this.myConnectionId] ?? null; }
  get pointedCard(): NomDeCodeCard | undefined { return this.state?.grid.find(c => c.id === this.myPointer && !c.isRevealed); }
  get clueError(): string | null { return this.state ? clueProblem(this.state, this.clueWord) : null; }
  get startProblem(): string | null { return this.state ? setupProblem(this.state) : null; }
  get currentSpymasterName(): string {
    const game = this.state;
    if (!game) return '';
    return game.names[spymasterOf(game, game.currentTeam)] ?? '';
  }
  /** Mid-game, a team whose spymaster dropped needs someone to take the key. */
  get myTeamNeedsSpymaster(): boolean {
    const game = this.state;
    if (!game || !this.myTeam || game.phase === 'Setup' || game.phase === 'GameOver' || this.amSpymaster) return false;
    const id = spymasterOf(game, this.myTeam);
    return !id || !this.room.players.some(p => p.connectionId === id && isConnected(p));
  }
  get recentTurns() { return (this.state?.log ?? []).slice(-4).reverse(); }

  get status(): string {
    const game = this.state;
    if (!game) return '';
    switch (game.phase) {
      case 'Setup': return 'Pick your teams';
      case 'ClueGiving':
        if (this.canGiveClue) return 'Your turn: give your team a clue';
        return `${game.currentTeam}'s spymaster is thinking`;
      case 'Guessing':
        if (this.canGuess) return `Find ${game.currentClue?.number ?? ''} for "${game.currentClue?.word ?? ''}"`;
        return `${game.currentTeam} is guessing`;
      case 'GameOver': return `${game.winner} team wins!`;
      default: return '';
    }
  }

  get winLine(): string {
    const game = this.state;
    if (!game?.winner) return '';
    return game.winReason === 'Assassin'
      ? `${other(game.winner)} found the assassin, so ${game.winner} wins.`
      : `${game.winner} found all their agents.`;
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
  }

  ngOnChanges(): void {
    const game = this.state;
    this.red = game ? membersOf(game, 'Red') : [];
    this.blue = game ? membersOf(game, 'Blue') : [];
    const playing = !!game && game.phase !== 'Setup';
    this.chrome.publish({
      status: this.status,
      progress: playing ? `Red ${game.redFound}/${game.redTotal} · Blue ${game.blueFound}/${game.blueTotal}` : '',
      ended: game?.phase === 'GameOver',
      scores: playing ? this.teams.map(team => ({
        id: team,
        name: `${team} team`,
        score: team === 'Red' ? `${game.redFound} of ${game.redTotal}` : `${game.blueFound} of ${game.blueTotal}`,
        active: game.phase !== 'GameOver' && game.currentTeam === team,
        isMe: team === this.myTeam
      })) : null
    });
    if (game) this.react(game);
  }

  /** Buzz the phones of the team whose turn just started, but never on a refresh. */
  private react(game: NomDeCodeState): void {
    const turn = `${game.phase}:${game.currentTeam}`;
    const changed = this.lastTeamTurn !== null && this.lastTeamTurn !== turn;
    this.lastTeamTurn = turn;
    if (!changed || this.isViewer) return;
    if (game.phase === 'ClueGiving') this.clueWord = '';
    if ((game.phase === 'ClueGiving' && this.canGiveClue) || (game.phase === 'Guessing' && this.canGuess)) this.vibrate(80);
  }

  members(team: NomDeCodeTeam): TeamMember[] { return team === 'Red' ? this.red : this.blue; }
  found(team: NomDeCodeTeam): number { return team === 'Red' ? this.state?.redFound ?? 0 : this.state?.blueFound ?? 0; }
  total(team: NomDeCodeTeam): number { return team === 'Red' ? this.state?.redTotal ?? 0 : this.state?.blueTotal ?? 0; }

  /** Initials of the agents pointing at a card, so the team can see what everyone's thinking. */
  pointersOn(card: NomDeCodeCard): string[] {
    const game = this.state;
    if (!game || card.isRevealed) return [];
    return Object.entries(game.pointers)
      .filter(([, cardId]) => cardId === card.id)
      .map(([id]) => (Array.from((game.names[id] ?? '?').trim())[0] ?? '?').toUpperCase());
  }

  cardLabel(card: NomDeCodeCard): string {
    const parts = [card.word];
    if (card.type && (card.isRevealed || this.showKey)) {
      parts.push(card.type === 'Neutral' ? 'bystander' : card.type === 'Assassin' ? 'assassin' : `${card.type} agent`);
    }
    if (card.isRevealed && card.revealedBy) parts.push('found');
    const pointing = this.pointersOn(card).length;
    if (pointing) parts.push(`${pointing} pointing`);
    return parts.join(', ');
  }

  // ---- Actions ----

  joinTeam(team: NomDeCodeTeam): Promise<void> { return this.send('JOIN_TEAM', { team }); }
  beSpymaster(): Promise<void> { return this.send('BE_SPYMASTER', {}); }
  shuffleTeams(): Promise<void> { return this.send('SHUFFLE_TEAMS', {}); }
  begin(): Promise<void> { return this.send('BEGIN', {}); }
  endTurn(): Promise<void> { return this.send('END_TURN', {}); }

  async giveClue(): Promise<void> {
    if (!this.canGiveClue || this.clueError) return;
    await this.send('GIVE_CLUE', { word: this.clueWord.trim(), number: this.clueNumber });
    this.clueWord = '';
    this.clueNumber = 1;
  }

  /** Tapping a word points at it for your team; the Guess button then confirms, so a stray tap never guesses. */
  tapCard(card: NomDeCodeCard): Promise<void> {
    if (!this.canGuess || card.isRevealed) return Promise.resolve();
    return this.send('POINT', { cardId: card.id });
  }

  guess(): Promise<void> {
    const card = this.pointedCard;
    if (!card || !this.canGuess) return Promise.resolve();
    return this.send('GUESS', { cardId: card.id });
  }

  private async send(type: string, payload: object): Promise<void> {
    if (this.sending) return;
    this.sending = true;
    this.changeDetector.markForCheck();
    try {
      await this.signalR.submitGameAction(type, payload);
    } catch {
      // The server ignores moves that came too late; the next update shows what really happened.
    } finally {
      this.sending = false;
      this.changeDetector.markForCheck();
    }
  }

  private vibrate(pattern: number | number[]): void {
    try {
      globalThis.navigator?.vibrate?.(pattern);
    } catch {
      // Not every phone can buzz.
    }
  }
}
