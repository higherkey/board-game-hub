import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SeatRailComponent } from './seat-rail.component';
import { Player } from '../../../../services/signalr.service';

describe('SeatRailComponent', () => {
  let fixture: ComponentFixture<SeatRailComponent>;
  let component: SeatRailComponent;

  const player = (overrides: Partial<Player>): Player => ({
    connectionId: 'c-' + (overrides.name ?? 'x'),
    name: 'Sam',
    isHost: false,
    isReady: false,
    isScreen: false,
    score: 0,
    ...overrides
  } as Player);

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SeatRailComponent] }).compileComponents();
    fixture = TestBed.createComponent(SeatRailComponent);
    component = fixture.componentInstance;
  });

  it('shows the room code', () => {
    component.roomCode = 'WXYZ';
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.seat-room-code').textContent.trim()).toBe('WXYZ');
  });

  it('gives each phone a seat with its name', () => {
    component.players = [player({ name: 'Ana' }), player({ name: 'Ben' })];
    fixture.detectChanges();
    const names = Array.from(fixture.nativeElement.querySelectorAll('.seat-name') as NodeListOf<HTMLElement>)
      .map(el => el.textContent?.trim());
    expect(names).toEqual(['Ana', 'Ben']);
  });

  it('asks people to scan the code when no phone has joined', () => {
    component.players = [];
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.seat-list')).toBeNull();
    expect(fixture.nativeElement.querySelector('.seat-empty').textContent).toContain('Scan the code');
  });

  it('marks the host and ready phones', () => {
    component.players = [player({ name: 'Ana', isHost: true, isReady: true }), player({ name: 'Ben' })];
    fixture.detectChanges();
    const seats = fixture.nativeElement.querySelectorAll('.seat') as NodeListOf<HTMLElement>;
    expect(seats[0].querySelector('.seat-flag')).not.toBeNull();
    expect(seats[0].querySelector('.seat-ready')).not.toBeNull();
    expect(seats[1].querySelector('.seat-flag')).toBeNull();
    expect(seats[1].querySelector('.seat-ready')).toBeNull();
  });

  it('lets seats wrap onto a second row instead of scrolling sideways', () => {
    component.players = [player({ name: 'Ana' })];
    fixture.detectChanges();
    const list = fixture.nativeElement.querySelector('.seat-list') as HTMLElement;
    expect(getComputedStyle(list).flexWrap).toBe('wrap');
    expect(getComputedStyle(list).overflowX).not.toBe('auto');
  });

  it('opens the players panel from its own button', () => {
    const spy = jasmine.createSpy('openPlayers');
    component.openPlayers.subscribe(spy);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('.seat-players') as HTMLButtonElement).click();
    expect(spy).toHaveBeenCalledTimes(1);
  });
});
