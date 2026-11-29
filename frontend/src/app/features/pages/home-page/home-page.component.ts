import { Component, OnInit, OnDestroy, ViewChild, ElementRef, inject, DestroyRef, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { RouterModule, Router } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { HomeHeroComponent } from '../../../components/home-hero/home-hero.component';
import { GameBoxComponent } from '../../../shared/components/game-box/game-box.component';
import { gameSlug } from '../../../shared/game-slug';
import { StatusBadgeComponent } from '../../../shared/components/status-badge/status-badge.component';
import { GameDataService, GameDefinition } from '../../../services/game-data.service';
import { SignalRService } from '../../../services/signalr.service';

@Component({
  selector: 'app-landing-page',
  standalone: true,
  imports: [CommonModule, RouterModule, FormsModule, HomeHeroComponent, GameBoxComponent, StatusBadgeComponent],
  templateUrl: './home-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './home-page.component.scss'
})
export class LandingPageComponent implements OnInit, OnDestroy {
  private readonly destroyRef = inject(DestroyRef);
  protected readonly slug = gameSlug;
  featuredGames: GameDefinition[] = [];
  roomCode: string = '';
  isCodeInputFocused: boolean = false;
  isValidating: boolean = false;
  codeError: string | null = null;
  private focusTimer?: ReturnType<typeof setTimeout>;
  private blurTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.focusTimer);
    clearTimeout(this.blurTimer);
  }

  @ViewChild('codeInput') codeInputRef?: ElementRef<HTMLInputElement>;

  constructor(
    private readonly gameDataService: GameDataService,
    private readonly signalRService: SignalRService,
    private readonly router: Router
  ) {}

  toggleCodeEntry(): void {
    if (this.isCodeInputFocused) {
      this.isCodeInputFocused = false;
      this.roomCode = '';
      this.codeError = null;
    } else {
      this.isCodeInputFocused = true;
      this.codeError = null;
      // Auto-focus the input after the tray appears
      clearTimeout(this.focusTimer);
      this.focusTimer = setTimeout(() => this.codeInputRef?.nativeElement.focus(), 50);
    }
  }

  onCodeCapClick(): void {
    if (this.isCodeInputFocused || this.roomCode) {
      void this.onJoinBtnClick();
    } else {
      this.toggleCodeEntry();
    }
  }


  async onJoinBtnClick(): Promise<void> {
    const cleanCode = this.roomCode ? this.roomCode.trim().toUpperCase() : '';
    // If no 4-letter code is entered, navigate directly to /play (Public Lobbies / Room Finder)
    if (!cleanCode || cleanCode.length < 4) {
      await this.router.navigate(['/play']);
      return;
    }

    // A 4-letter code was typed -> validate it before connecting
    this.isValidating = true;
    this.codeError = null;

    try {
      const isValid = await this.signalRService.validateRoomCode(cleanCode);
      if (isValid) {
        await this.router.navigate(['/game', cleanCode]);
      } else {
        this.codeError = `Room "${cleanCode}" not found. Check code or click Join to browse rooms.`;
      }
    } catch (err) {
      this.codeError = 'Unable to verify room code right now. Please try again.';
    } finally {
      this.isValidating = false;
    }
  }

  onCodeInput(): void {
    this.codeError = null;
  }

  onCodeFocus(): void {
    clearTimeout(this.blurTimer);
    this.isCodeInputFocused = true;
    this.codeError = null;
  }

  onCodeBlur(): void {
    // Only close if the tray input loses focus AND no code was typed
    // Delay to allow click on the Go button to fire first
    clearTimeout(this.blurTimer);
    this.blurTimer = setTimeout(() => {
      if (!this.roomCode || this.roomCode.trim().length === 0) {
        this.isCodeInputFocused = false;
      }
    }, 200);
  }

  ngOnInit(): void {
    this.gameDataService.games$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(games => {
      if (games) {
        const visibleStatuses = new Set(['Deployed', 'Testing']);
        // The API returns games in database order, where new games come last, while the
        // bundled catalogue is sorted by id. Sort the same way so the shelf doesn't change
        // once the API answers.
        this.featuredGames = games
          .filter(g => visibleStatuses.has(g.status))
          .sort((a, b) => Number(a.id > b.id) - Number(a.id < b.id))
          .slice(0, 6);
      }
    });

    this.gameDataService.refreshGames();
  }
}

