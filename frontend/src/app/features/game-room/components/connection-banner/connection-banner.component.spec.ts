import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConnectionBannerComponent } from './connection-banner.component';

describe('ConnectionBannerComponent', () => {
  let fixture: ComponentFixture<ConnectionBannerComponent>;

  function show(status: string): HTMLElement {
    fixture.componentRef.setInput('status', status);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    fixture = TestBed.createComponent(ConnectionBannerComponent);
  });

  it('stays hidden while connected or first connecting', () => {
    expect(show('Connected').querySelector('.conn-banner')).toBeNull();
    expect(show('Connecting').querySelector('.conn-banner')).toBeNull();
  });

  it('says it is reconnecting and that the seat is saved', () => {
    const el = show('Reconnecting');
    expect(el.textContent).toContain('Reconnecting');
    expect(el.textContent).toContain('seat is saved');
    expect(el.querySelector('.conn-btn')).toBeNull();
  });

  it('offers Reconnect once the connection is lost', () => {
    let clicked = 0;
    fixture.componentInstance.reconnect.subscribe(() => clicked++);
    for (const status of ['Disconnected', 'Error']) {
      const el = show(status);
      expect(el.textContent).toContain('Connection lost');
      el.querySelector<HTMLButtonElement>('.conn-btn')!.click();
    }
    expect(clicked).toBe(2);
  });
});
