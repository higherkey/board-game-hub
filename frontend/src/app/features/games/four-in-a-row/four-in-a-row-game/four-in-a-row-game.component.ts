import { Component, Input, inject, ChangeDetectionStrategy, OnChanges, OnInit, TemplateRef, ViewChild, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { SignalRService } from '../../../../services/signalr.service';
import { FourInARowRoom, absentPlayer } from '../four-in-a-row.models';
import { FourInARowBoardComponent } from '../four-in-a-row-board/four-in-a-row-board.component';
import { FourInARowPlayerComponent } from '../four-in-a-row-player/four-in-a-row-player.component';
import { FourInARowRulesComponent } from '../four-in-a-row-rules/four-in-a-row-rules.component';
import { GameChromeService, TableauEntry } from '../../../game-room/services/game-chrome.service';
import { TableauRingComponent } from '../../shared/components/tableau-ring/tableau-ring.component';

@Component({
  selector: 'app-four-in-a-row-game',
  standalone: true,
  imports: [CommonModule, FourInARowBoardComponent, FourInARowPlayerComponent, FourInARowRulesComponent, TableauRingComponent],
  templateUrl: './four-in-a-row-game.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./four-in-a-row-game.component.scss']
})
export class FourInARowGameComponent implements OnInit, OnChanges {
  @Input() room?: FourInARowRoom;
  private readonly signalr = inject(SignalRService);
  private readonly chrome = inject(GameChromeService);
  private readonly cdr = inject(ChangeDetectorRef);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;
  @Input() myConnectionId: string = '';
  @Input() isHost: boolean = false;
  @Input() isCreator: boolean = false;
  @Input() isHand: boolean = false;
  @Input() isScreen: boolean = false;
  @Input() isTable: boolean = false;

  rematchPending = false;
  rematchError = '';

  playerName(id: string): string {
    return this.room?.players.find(p => p.connectionId === id)?.name ?? 'Player';
  }

  get status(): string {
    const state = this.room?.gameData;
    if (!state) return 'Waiting for the board…';
    if (state.phase === 'GameOver') {
      if (!state.winnerId) return 'Draw! The board is full.';
      return state.wonByForfeit ? `${this.playerName(state.winnerId)} wins. The other player left.` : `${this.playerName(state.winnerId)} wins!`;
    }
    if (this.room?.isPaused) return 'Game paused';
    const absent = absentPlayer(this.room);
    if (absent) return `${absent.name || 'A player'} left. Waiting for them to rejoin.`;
    return `${this.playerName(state.currentPlayerId)}’s turn`;
  }

  /** Match count for a run of rematches; nothing for a single match. */
  get progress(): string {
    const state = this.room?.gameData;
    const match = state?.matchNumber ?? 1;
    if (match <= 1) return '';
    const draws = state?.draws ?? 0;
    return `Match ${match}${draws ? ` · ${draws} ${draws === 1 ? 'draw' : 'draws'}` : ''}`;
  }

  /** Who plays which colour, with wins once a rematch makes a series; the player to move marked. */
  get entries(): TableauEntry[] {
    const state = this.room?.gameData;
    const series = (state?.matchNumber ?? 1) > 1 || this.room?.players.some(p => (p.score ?? 0) > 0);
    return (state?.playerOrder ?? []).map((id, index) => {
      const colour = index === 0 ? 'Red' : 'Yellow';
      const wins = this.room?.players.find(p => p.connectionId === id)?.score ?? 0;
      return {
        id, name: this.playerName(id), score: series ? `${colour} · ${wins} ${wins === 1 ? 'win' : 'wins'}` : colour,
        active: state?.phase === 'Playing' && id === state.currentPlayerId, isMe: id === this.myConnectionId
      };
    });
  }

  ngOnInit(): void {
    this.chrome.rules.set(this.rules);
  }

  ngOnChanges(): void {
    if (this.room?.gameData?.phase !== 'GameOver') { this.rematchPending = false; this.rematchError = ''; }
    this.chrome.publish({ status: this.status, progress: this.progress, scores: this.entries, ended: this.room?.gameData?.phase === 'GameOver' });
  }

  drop(column: number): void {
    if (this.isScreen || this.room?.isPaused || this.room?.state !== 'Playing' ||
        this.room?.gameData?.phase !== 'Playing' || this.room.gameData.currentPlayerId !== this.myConnectionId) return;
    this.signalr.sendGameAction('DROP', { column });
  }

  claimWin(): void {
    if (this.isScreen || this.room?.gameData?.phase !== 'Playing') return;
    this.signalr.sendGameAction('CLAIM_WIN', {});
  }

  playAgain(): void {
    if (this.rematchPending || this.room?.gameData?.phase !== 'GameOver') return;
    this.rematchPending = true;
    this.rematchError = '';
    this.signalr.playAgain().catch(() => {
      this.rematchPending = false;
      this.rematchError = 'Couldn’t start the rematch. Try again.';
      this.cdr.markForCheck();
    });
  }
}
