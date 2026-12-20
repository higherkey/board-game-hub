import { ComponentFixture, TestBed } from '@angular/core/testing';
import { VideoChatComponent } from './video-chat.component';
import { WebRTCService } from '../../../../services/webrtc.service';
import { SignalRService } from '../../../../services/signalr.service';
import { ToastService } from '../../../../shared/services/toast.service';
import { ActivatedRoute } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { CommonModule } from '@angular/common';

describe('VideoChatComponent', () => {
    let component: VideoChatComponent;
    let fixture: ComponentFixture<VideoChatComponent>;
    let mockWebRTCService: any;
    let mockSignalRService: any;
    let mockToastService: any;

    let playersSubject = new BehaviorSubject<any[]>([]);
    let remoteStreamsSubject = new BehaviorSubject<any[]>([]);

    beforeEach(async () => {
        mockWebRTCService = {
            initLocalStream: jasmine.createSpy('initLocalStream').and.returnValue(Promise.resolve({
                getTracks: () => [],
                getAudioTracks: () => [{ enabled: true }],
                getVideoTracks: () => [{ enabled: true }]
            })),
            stopLocalStream: jasmine.createSpy('stopLocalStream'),
            startCall: jasmine.createSpy('startCall'),
            remoteStreams$: remoteStreamsSubject.asObservable()
        };

        mockSignalRService = {
            getConnectionId: () => 'me',
            players$: playersSubject
        };

        mockToastService = {
            showError: jasmine.createSpy('showError')
        };

        await TestBed.configureTestingModule({
            imports: [VideoChatComponent, CommonModule], // Standalone
            providers: [
                { provide: WebRTCService, useValue: mockWebRTCService },
                { provide: SignalRService, useValue: mockSignalRService },
                { provide: ToastService, useValue: mockToastService },
                { provide: ActivatedRoute, useValue: { snapshot: { paramMap: { get: () => 'CODE' } } } }
            ]
        }).compileComponents();

        fixture = TestBed.createComponent(VideoChatComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('should join video calls initLocalStream', async () => {
        await component.joinVideo();
        expect(mockWebRTCService.initLocalStream).toHaveBeenCalled();
        expect(component.isVideoActive).toBeTrue();
    });

    it('should join voice without requesting the camera', async () => {
        await component.joinVoice();
        expect(mockWebRTCService.initLocalStream).toHaveBeenCalledWith(false, false);
        expect(component.voiceOnly).toBeTrue();
        expect(component.isVideoActive).toBeTrue();
    });

    it('preserves mute when rejoining voice until explicitly unmuted', async () => {
        const firstTrack = { enabled: true, stop: jasmine.createSpy('stop') };
        const replacementTrack = { enabled: true, stop: jasmine.createSpy('stop') };
        const tracks = [firstTrack, replacementTrack];
        let currentTrack = firstTrack;
        mockWebRTCService.initLocalStream.and.callFake(async (_video: boolean, audioMuted: boolean) => {
            currentTrack = tracks.shift()!;
            currentTrack.enabled = !audioMuted;
            const track = currentTrack;
            return { getAudioTracks: () => [track] };
        });
        mockWebRTCService.stopLocalStream.and.callFake(() => currentTrack.stop());
        playersSubject.next([{ connectionId: 'peer' }]);
        try {
            await component.joinVoice();
            expect(firstTrack.enabled).toBeTrue();
            component.toggleAudio();
            expect(firstTrack.enabled).toBeFalse();
            component.leaveVideo();
            expect(firstTrack.stop).toHaveBeenCalledTimes(1);

            mockWebRTCService.startCall.and.callFake(() => {
                expect(replacementTrack.enabled).toBeFalse();
            });
            mockWebRTCService.startCall.calls.reset();
            await component.joinVoice();
            expect(mockWebRTCService.initLocalStream).toHaveBeenCalledWith(false, true);
            expect(mockWebRTCService.startCall).toHaveBeenCalledOnceWith('peer');
            expect(component.isAudioMuted).toBeTrue();
            expect(replacementTrack.enabled).toBeFalse();

            component.toggleAudio();
            expect(component.isAudioMuted).toBeFalse();
            expect(replacementTrack.enabled).toBeTrue();
        } finally {
            playersSubject.next([]);
        }
    });

    it('should toggle audio', async () => {
        await component.joinVideo();
        component.toggleAudio();
        expect(component.isAudioMuted).toBeTrue();
    });

    it('should leave video stops stream', () => {
        component.isVideoActive = true;
        component.leaveVideo();
        expect(mockWebRTCService.stopLocalStream).toHaveBeenCalled();
        expect(component.isVideoActive).toBeFalse();
    });
});
