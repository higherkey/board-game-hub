import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictophoneDrawingComponent } from './pictophone-drawing.component';

describe('PictophoneDrawingComponent', () => {
    let component: PictophoneDrawingComponent;
    let fixture: ComponentFixture<PictophoneDrawingComponent>;

    beforeEach(async () => {
        await TestBed.configureTestingModule({
            imports: [PictophoneDrawingComponent]
        })
            .compileComponents();

        fixture = TestBed.createComponent(PictophoneDrawingComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('hands in a blank page when time runs out with nothing drawn', () => {
        const sent: string[] = [];
        component.imageSubmitted.subscribe(v => sent.push(v));
        component.timeLeft = 0;
        component.ngOnChanges({ timeLeft: {} as any });
        expect(sent).toEqual(['']);
    });

    it('stays handed in after a reload', () => {
        component.alreadySubmitted = true;
        expect(component.submitted).toBeTrue();
    });
});
