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

  const overlay = () => fixture.nativeElement.querySelector('.qr-overlay');

  it('encodes the room join URL', () => {
    expect(component.qrSrc).toContain('api.qrserver.com');
    expect(component.qrSrc).toContain(encodeURIComponent(globalThis.location.origin + '/game/TEST'));
  });

  it('sizes itself from the size input', () => {
    fixture.componentRef.setInput('size', 200);
    fixture.detectChanges();
    expect(getComputedStyle(fixture.nativeElement as HTMLElement).inlineSize).toBe('200px');
  });

  it('opens full screen on click and closes on overlay click', () => {
    expect(overlay()).toBeNull();
    fixture.nativeElement.querySelector('.qr-thumb').click();
    fixture.detectChanges();
    expect(overlay()).not.toBeNull();

    overlay().click();
    fixture.detectChanges();
    expect(overlay()).toBeNull();
  });

  it('closes on Escape', () => {
    component.open();
    fixture.detectChanges();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(overlay()).toBeNull();
  });
});
