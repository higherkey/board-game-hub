import { TestBed } from '@angular/core/testing';
import { PoppycockGameComponent } from './poppycock-game.component';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { SignalRService } from '../../../../services/signalr.service';
import { poppyRoom, poppyState } from '../poppycock.testing';

describe('PoppycockGameComponent', () => {
  it('shows the board on the Table and fills the room chrome', () => {
    TestBed.configureTestingModule({
      imports: [PoppycockGameComponent],
      providers: [GameChromeService, { provide: SignalRService, useValue: jasmine.createSpyObj('SignalRService', ['sendGameAction']) }]
    });
    const fixture = TestBed.createComponent(PoppycockGameComponent);
    fixture.componentRef.setInput('room', poppyRoom(poppyState({ playerSubmissions: { p2: 'A boat' } })));
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('app-poppycock-board .poppy-word')!.textContent).toContain('Groke');
    const chrome = TestBed.inject(GameChromeService);
    expect(chrome.status()).toBe('Writing fakes: 1 of 2 in');
    expect(chrome.progress()).toBe('Round 1 of 3');
    expect(chrome.scores()!.length).toBe(3);
    expect(chrome.rules()).not.toBeNull();
  });
});
