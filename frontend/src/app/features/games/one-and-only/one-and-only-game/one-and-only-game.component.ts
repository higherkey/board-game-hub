import { ChangeDetectionStrategy, Component, Input, OnChanges, OnInit, TemplateRef, ViewChild, inject } from '@angular/core';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { OneAndOnlyBoardComponent } from '../one-and-only-board/one-and-only-board.component';
import { OneAndOnlyPlayerComponent } from '../one-and-only-player/one-and-only-player.component';
import { OneAndOnlyRulesComponent } from '../one-and-only-rules/one-and-only-rules.component';
import { OneAndOnlyState, isConnectedHand, needsSync, progressFor, statusFor, teamEntries } from '../one-and-only.models';

/**
 * One & Only on both devices. A Table (the TV) shows the clues the guesser may see and never the word;
 * a Hand shows the word to clue givers and the guess box to the guesser. With no TV, the guesser's phone shows the clues.
 */
@Component({
  selector: 'app-one-and-only-game',
  standalone: true,
  imports: [OneAndOnlyBoardComponent, OneAndOnlyPlayerComponent, OneAndOnlyRulesComponent],
  templateUrl: './one-and-only-game.component.html',
  changeDetection: ChangeDetectionStrategy.Eager
})
export class OneAndOnlyGameComponent implements OnInit, OnChanges {
  private readonly chrome = inject(GameChromeService, { optional: true });
  private readonly signalR = inject(SignalRService);
  @ViewChild('rules', { static: true }) private readonly rules!: TemplateRef<unknown>;

  @Input() room!: Room;
  @Input() myConnectionId = '';
  @Input() isHost = false;
  @Input() isCreator = false;
  @Input() isHand = false;
  @Input() isScreen = false;
  @Input() isTable = false;

  private lastSyncTurn = -1;

  get state(): OneAndOnlyState | null {
    return (this.room?.gameData as OneAndOnlyState) ?? null;
  }

  get isViewer(): boolean {
    return this.isScreen || this.isTable;
  }

  ngOnInit(): void {
    this.chrome?.rules.set(this.rules);
  }

  ngOnChanges(): void {
    const state = this.state;
    this.chrome?.publish({
      status: statusFor(state, this.room, this.myConnectionId, this.isViewer),
      progress: progressFor(state),
      scores: teamEntries(state),
      ended: state?.phase === 'GameOver'
    });
    this.nudgeIfStuck(state);
  }

  send(event: { type: string; payload?: Record<string, unknown> }): void {
    this.signalR.sendGameAction(event.type, event.payload ?? {});
  }

  /**
   * The server only moves on when someone acts. If the last writer drops out, every clue is in but nobody acts,
   * so one device (the TV, or with no TV the first connected Hand) asks the server to catch up, once per card.
   */
  private nudgeIfStuck(state: OneAndOnlyState | null): void {
    if (!state || this.room?.isPaused || !needsSync(this.room, state) || this.lastSyncTurn === state.turn) return;
    if (!this.isPacer()) return;
    this.lastSyncTurn = state.turn;
    this.send({ type: 'SYNC' });
  }

  private isPacer(): boolean {
    if (this.isViewer) return true;
    const players = (this.room?.players ?? []) as { connectionId: string; isScreen: boolean; isConnected?: boolean }[];
    if (players.some(p => p.isScreen && p.isConnected !== false)) return false;
    return players.find(p => isConnectedHand(this.room, p.connectionId))?.connectionId === this.myConnectionId;
  }
}
