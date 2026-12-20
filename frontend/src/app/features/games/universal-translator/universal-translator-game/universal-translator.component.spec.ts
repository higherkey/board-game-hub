import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SimpleChange } from '@angular/core';
import { UniversalTranslatorComponent } from './universal-translator.component';
import { SignalRService } from '../../../../services/signalr.service';
import { resetServerClock } from '../../../../shared/server-clock';

describe('UniversalTranslatorComponent', () => {
    let component: UniversalTranslatorComponent;
    let fixture: ComponentFixture<UniversalTranslatorComponent>;
    let mockSignalRService: any;

    const players = [
        { connectionId: 'mock-id', name: 'Me', isScreen: false },
        { connectionId: 'p2', name: 'Bo', isScreen: false },
        { connectionId: 'tv', name: 'TV', isScreen: true }
    ];

    /** Feeds a room to the component the way Angular does, then returns the component. */
    const setRoom = (gameData: any, extra: any = {}) => {
        component.room = { players, gameData, ...extra } as any;
        component.ngOnChanges({ room: new SimpleChange(null, component.room, true) });
        return component;
    };

    beforeEach(async () => {
        mockSignalRService = jasmine.createSpyObj('SignalRService', [
            'getConnectionId', 'forceUniversalTranslatorPhase', 'submitUniversalTranslatorToken',
            'pickUniversalTranslatorWord', 'submitUniversalTranslatorVote'
        ]);
        mockSignalRService.getConnectionId.and.returnValue('mock-id');

        await TestBed.configureTestingModule({
            imports: [UniversalTranslatorComponent],
            providers: [
                { provide: SignalRService, useValue: mockSignalRService }
            ]
        })
            .compileComponents();

        fixture = TestBed.createComponent(UniversalTranslatorComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    afterEach(() => component.ngOnDestroy());

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('shows the word to the Main Computer, who cannot vote for the J', () => {
        setRoom({ phase: 'Day', roles: { 'mock-id': 'MainComputer' }, targetWord: 'Comet' });
        expect(component.myTargetWord).toBe('Comet');
        expect(component.isMainComputer).toBeTrue();
        expect(component.canVoteForJ).toBeFalse();
        expect(component.getRoleClass()).toBe('text-cyan-400');
    });

    it('hides the word from the Crew, who can vote', () => {
        setRoom({ phase: 'Day', roles: { 'mock-id': 'Crew' }, targetWord: 'Comet' });
        expect(component.myTargetWord).toBeNull();
        expect(component.canVoteForJ).toBeTrue();
        expect(component.getRoleDescription()).toContain('Find the hidden J');
    });

    it('treats a player with no role, like the Table, as a Spectator who cannot vote', () => {
        setRoom({ phase: 'Day', roles: { p2: 'Crew' } });
        expect(component.myRole).toBe('Spectator');
        expect(component.canVoteForJ).toBeFalse();
        expect(component.getRoleDescription()).toBe('Observing data stream...');
    });

    it('lists the other players, leaving out me and the Table', () => {
        setRoom({ roles: {} });
        expect(component.otherPlayers.map(p => p.connectionId)).toEqual(['p2']);
    });

    it('sends tokens and picks words only as the Main Computer', () => {
        setRoom({ roles: { 'mock-id': 'J' } });
        expect(component.isJ).toBeTrue();
        component.sendToken('Yes');
        component.pickWord('Comet');
        expect(mockSignalRService.submitUniversalTranslatorToken).not.toHaveBeenCalled();
        expect(mockSignalRService.pickUniversalTranslatorWord).not.toHaveBeenCalled();

        setRoom({ roles: { 'mock-id': 'MainComputer' } });
        component.sendToken('Yes');
        component.pickWord('Comet');
        expect(mockSignalRService.submitUniversalTranslatorToken).toHaveBeenCalledWith('Yes');
        expect(mockSignalRService.pickUniversalTranslatorWord).toHaveBeenCalledWith('Comet');
    });

    it('records my vote and sends it', () => {
        component.vote('p2');
        expect(component.myVote).toBe('p2');
        expect(mockSignalRService.submitUniversalTranslatorVote).toHaveBeenCalledWith('p2');
    });

    it('reads token limits and labels tokens, roles and end reasons', () => {
        setRoom({ tokenLimits: { Yes: 3 } });
        expect(component.getTokenRemaining('Yes')).toBe(3);
        expect(component.getTokenRemaining('No')).toBe(0);
        expect(['Yes', 'No', 'Maybe', 'So Close', 'Way Off', 'Correct', 'Other'].map(t => component.getTokenClass(t)))
            .toEqual(['text-green-400', 'text-red-400', 'text-yellow-400', 'text-purple-400', 'text-gray-400', 'text-cyan-400 font-extrabold', 'text-white']);
        expect(['WordGuessed', 'TimeExpired', 'JFound', 'JEscaped', 'EmpathAssassinated'].every(r => component.formatEndReason(r) !== r)).toBeTrue();
        expect(component.formatEndReason('')).toBe('Mission Terminated.');
        component.myRole = 'J';
        expect(component.getRoleClass()).toBe('text-red-500');
        expect(component.getRoleDescription()).toContain('Sabotage');
        component.myRole = 'Empath';
        expect(component.getRoleClass()).toBe('text-purple-400');
        expect(component.getRoleDescription()).toContain('Guide');
        component.myRole = 'Crew';
        expect(component.getRoleClass()).toBe('text-blue-300');
        component.myRole = 'MainComputer';
        expect(component.getRoleDescription()).toContain('binary');
    });

    describe('clock', () => {
        beforeEach(() => {
            resetServerClock();
            jasmine.clock().install();
            jasmine.clock().mockDate(new Date('2026-01-01T00:00:00Z'));
        });
        afterEach(() => {
            // Clear the component's fake interval before the real timers come back.
            component.ngOnDestroy();
            jasmine.clock().uninstall();
        });

        it('counts down, then the host sends the crew to vote when the Day runs out', () => {
            component.isHost = true;
            setRoom({ phase: 'Day', roles: {} }, { roundEndTime: '2026-01-01T00:01:05Z' });
            jasmine.clock().tick(1000);
            expect(component.timerDisplay).toBe('1:04');
            jasmine.clock().tick(65_000);
            expect(component.timerDisplay).toBe('00:00');
            expect(mockSignalRService.forceUniversalTranslatorPhase).toHaveBeenCalledOnceWith('VotingForJ');
        });

        it('leaves the phase alone on a guest device', () => {
            setRoom({ phase: 'Day', roles: {} }, { roundEndTime: '2026-01-01T00:00:01Z' });
            jasmine.clock().tick(2000);
            expect(mockSignalRService.forceUniversalTranslatorPhase).not.toHaveBeenCalled();
        });

        it('leaves the phase alone once the Day is over', () => {
            component.isHost = true;
            setRoom({ phase: 'VotingForJ', roles: {} }, { roundEndTime: '2026-01-01T00:00:01Z' });
            jasmine.clock().tick(2000);
            expect(mockSignalRService.forceUniversalTranslatorPhase).not.toHaveBeenCalled();
        });
    });
});
