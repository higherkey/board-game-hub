import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DeepfakeRulesComponent } from './deepfake-rules.component';

describe('DeepfakeRulesComponent', () => {
    let fixture: ComponentFixture<DeepfakeRulesComponent>;

    beforeEach(async () => {
        await TestBed.configureTestingModule({ imports: [DeepfakeRulesComponent] }).compileComponents();
        fixture = TestBed.createComponent(DeepfakeRulesComponent);
        fixture.detectChanges();
    });

    it('explains the roles, the two laps and the scoring', () => {
        const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
        expect(text).toContain('AI');
        expect(text).toContain('one line');
        expect(text).toContain('twice');
        expect(text).toContain('Each artist +1');
    });
});
