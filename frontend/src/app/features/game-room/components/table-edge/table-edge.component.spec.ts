import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TableEdgeComponent } from './table-edge.component';
import { RoundClock } from '../../../../shared/round-timing';

describe('TableEdgeComponent', () => {
  let fixture: ComponentFixture<TableEdgeComponent>;
  let component: TableEdgeComponent;
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [TableEdgeComponent] }).compileComponents();
    fixture = TestBed.createComponent(TableEdgeComponent);
    component = fixture.componentInstance;
  });

  it('shows the status and progress', () => {
    component.status = "Guesty's turn";
    component.progress = 'Round 2 / 5';
    fixture.detectChanges();
    expect(el().querySelector('.table-edge-status')!.textContent!.trim()).toBe("Guesty's turn");
    expect(el().querySelector('.table-edge-progress')!.textContent!.trim()).toBe('Round 2 / 5');
  });

  it('shows the clock while a round is running and hides it when idle', () => {
    component.clock = { state: 'idle', text: '', urgent: false } as RoundClock;
    fixture.detectChanges();
    expect(el().querySelector('.table-edge-clock')).toBeNull();

    component.clock = { state: 'running', text: '00:09', urgent: true } as RoundClock;
    fixture.detectChanges();
    const clock = el().querySelector('.table-edge-clock') as HTMLElement;
    expect(clock.textContent!.trim()).toBe('00:09');
    expect(clock.classList).toContain('is-urgent');
  });

  it('is hidden from screen readers so the status is announced once, by the game bar', () => {
    fixture.detectChanges();
    expect(el().getAttribute('aria-hidden')).toBe('true');
  });

  it('turns the band 180° only when rotated', () => {
    expect(el().classList).not.toContain('rotated');
    component.rotated = true;
    fixture.detectChanges();
    expect(el().classList).toContain('rotated');
  });
});
