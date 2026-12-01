import { ComponentFixture, TestBed } from '@angular/core/testing';
import { RoomQrComponent } from './room-qr.component';

describe('RoomQrComponent', () => {
  let fixture: ComponentFixture<RoomQrComponent>;
  let component: RoomQrComponent;

  beforeEach(() => {
    fixture = TestBed.createComponent(RoomQrComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('roomCode', 'TEST');
    fixture.detectChanges();
  });

  afterEach(() => component.close());

  const dialog = () => fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;

  it('encodes the room join URL', () => {
    expect(component.qrSrc).toContain('api.qrserver.com');
    expect(component.qrSrc).toContain(encodeURIComponent(globalThis.location.origin + '/game/TEST'));
  });

  it('sizes itself from the size input', () => {
    fixture.componentRef.setInput('size', 200);
    fixture.detectChanges();
    expect(getComputedStyle(fixture.nativeElement as HTMLElement).inlineSize).toBe('200px');
  });

  it('opens as a modal dialog on click and closes on a tap', () => {
    expect(dialog().open).toBeFalse();
    fixture.nativeElement.querySelector('.qr-thumb').click();
    expect(dialog().open).toBeTrue();
    expect(dialog().matches(':modal')).toBeTrue();

    fixture.nativeElement.querySelector('.qr-sheet').click();
    expect(dialog().open).toBeFalse();
    expect(component.expanded).toBeFalse();
  });

  it('tracks the browser closing it (Escape)', () => {
    component.open();
    dialog().close();
    dialog().dispatchEvent(new Event('close'));
    expect(component.expanded).toBeFalse();
  });
});
