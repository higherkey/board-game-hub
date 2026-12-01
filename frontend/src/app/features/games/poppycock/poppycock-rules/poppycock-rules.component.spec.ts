import { TestBed } from '@angular/core/testing';
import { PoppycockRulesComponent } from './poppycock-rules.component';

describe('PoppycockRulesComponent', () => {
  it('explains the Dasher and lists every way to score', () => {
    TestBed.configureTestingModule({ imports: [PoppycockRulesComponent] });
    const fixture = TestBed.createComponent(PoppycockRulesComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Dasher');
    expect(el.querySelectorAll('.poppy-rules-row').length).toBe(4);
    expect(el.textContent).toContain('+2');
  });
});
