import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictophoneInputComponent } from './pictophone-input.component';
import { SignalRService } from '../../../../services/signalr.service';
import { FormsModule } from '@angular/forms';

describe('PictophoneInputComponent', () => {
    let component: PictophoneInputComponent;
    let fixture: ComponentFixture<PictophoneInputComponent>;
    let mockSignalRService: any;

    beforeEach(async () => {
        mockSignalRService = {
            getPictophoneSuggestions: jasmine.createSpy('getPictophoneSuggestions').and.returnValue(Promise.resolve([]))
        };

        await TestBed.configureTestingModule({
            imports: [PictophoneInputComponent, FormsModule],
            providers: [
                { provide: SignalRService, useValue: mockSignalRService }
            ]
        })
            .compileComponents();

        fixture = TestBed.createComponent(PictophoneInputComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('hands in whatever is typed when time runs out', () => {
        const sent: string[] = [];
        component.submitted.subscribe(v => sent.push(v));
        component.inputValue = '  A robot  ';
        component.timeLeft = 0;
        component.ngOnChanges({ timeLeft: {} as any });
        expect(sent).toEqual(['A robot']);
        expect(component.isSubmitted).toBeTrue();
    });
});
