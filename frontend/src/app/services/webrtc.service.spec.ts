import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { WebRTCService } from './webrtc.service';
import { SignalRService } from './signalr.service';
import { Subject, BehaviorSubject } from 'rxjs';

const setRemoteDescriptionSpy = jasmine.createSpy('setRemoteDescription').and.returnValue(Promise.resolve());

// Mock RTCPeerConnection
class MockRTCPeerConnection {
    localDescription: any;
    remoteDescription: any;
    onicecandidate: any;
    ontrack: any;
    oniceconnectionstatechange: any;
    iceConnectionState: string = 'new';

    static get setRemoteDescriptionSpy() { return setRemoteDescriptionSpy; }

    addTrack = jasmine.createSpy('addTrack');
    createOffer = jasmine.createSpy('createOffer').and.returnValue(Promise.resolve({ type: 'offer', sdp: 'fake-offer' }));
    createAnswer = jasmine.createSpy('createAnswer').and.returnValue(Promise.resolve({ type: 'answer', sdp: 'fake-answer' }));
    setLocalDescription = jasmine.createSpy('setLocalDescription').and.returnValue(Promise.resolve());
    setRemoteDescription = setRemoteDescriptionSpy;
    addIceCandidate = jasmine.createSpy('addIceCandidate').and.returnValue(Promise.resolve());
    close = jasmine.createSpy('close');
}

describe('WebRTCService', () => {
    let service: WebRTCService;
    let mockSignalR: any;

    let offerSub = new Subject<any>();
    let answerSub = new Subject<any>();
    let candidateSub = new Subject<any>();

    beforeEach(() => {
        mockSignalR = {
            offerReceived$: offerSub.asObservable(),
            answerReceived$: answerSub.asObservable(),
            iceCandidateReceived$: candidateSub.asObservable(),
            sendOffer: jasmine.createSpy('sendOffer').and.returnValue(Promise.resolve()),
            sendAnswer: jasmine.createSpy('sendAnswer').and.returnValue(Promise.resolve()),
            sendIceCandidate: jasmine.createSpy('sendIceCandidate'),
            turnServerCredentials$: new BehaviorSubject(null)
        };

        (globalThis as any).RTCPeerConnection = MockRTCPeerConnection;
        (globalThis as any).RTCSessionDescription = class { constructor(public init: any) { } };
        (globalThis as any).RTCIceCandidate = class { constructor(public init: any) { } };

        TestBed.configureTestingModule({
            providers: [
                WebRTCService,
                { provide: SignalRService, useValue: mockSignalR }
            ]
        });
        service = TestBed.inject(WebRTCService);
    });

    it('should be created', () => {
        expect(service).toBeTruthy();
    });

    it('disables audio before sharing a muted voice stream', async () => {
        const track = { enabled: true };
        const stream = { getTracks: () => [track], getAudioTracks: () => [track] } as unknown as MediaStream;
        const getUserMediaSpy = spyOn(navigator.mediaDevices, 'getUserMedia').and.resolveTo(stream);
        const peerConnection = new MockRTCPeerConnection();
        peerConnection.addTrack.and.callFake(() => expect(track.enabled).toBeFalse());
        const peerSpy = spyOn(globalThis, 'RTCPeerConnection').and.returnValue(
            peerConnection as unknown as RTCPeerConnection
        );

        await service.initLocalStream(false, true);
        expect(getUserMediaSpy).toHaveBeenCalledOnceWith({ video: false, audio: true });
        expect(track.enabled).toBeFalse();
        await service.startCall('peer1');
        expect(peerSpy).toHaveBeenCalled();
        expect(peerConnection.addTrack).toHaveBeenCalledOnceWith(track, stream);
    });

    it('should create PeerConnection when starting call', async () => {
        await service.startCall('peer1');
        expect(mockSignalR.sendOffer).toHaveBeenCalledWith('peer1', jasmine.stringMatching('fake-offer'));
    });

    it('should ask to receive video even when joining voice only', async () => {
        await service.startCall('voicePeer');
        const pc = (service as any).peerConnections.get('voicePeer');
        expect(pc.createOffer).toHaveBeenCalledWith({ offerToReceiveAudio: true, offerToReceiveVideo: true });
    });

    it('should request the microphone only for a voice join', async () => {
        const track = { enabled: true };
        const media = spyOn(navigator.mediaDevices, 'getUserMedia')
            .and.resolveTo({ getAudioTracks: () => [track], getTracks: () => [] } as any);
        await service.initLocalStream(false);
        expect(media).toHaveBeenCalledWith({ video: false, audio: true });
        expect(track.enabled).toBeTrue();
    });

    it('should mute the stream before returning it when already muted', async () => {
        const track = { enabled: true };
        spyOn(navigator.mediaDevices, 'getUserMedia').and.resolveTo({ getAudioTracks: () => [track], getTracks: () => [] } as any);
        await service.initLocalStream(true, true);
        expect(track.enabled).toBeFalse();
    });

    it('should pass on a refused microphone', async () => {
        spyOn(navigator.mediaDevices, 'getUserMedia').and.rejectWith(new Error('denied'));
        spyOn(console, 'error');
        await expectAsync(service.initLocalStream(false)).toBeRejectedWithError('denied');
    });

    it('should handle incoming offer', fakeAsync(() => {
        const fakeOffer = { senderId: 'sender1', sdp: JSON.stringify({ type: 'offer', sdp: 'remote-offer' }) };
        offerSub.next(fakeOffer);
        tick(100);
        expect(mockSignalR.sendAnswer).toHaveBeenCalledWith('sender1', jasmine.stringMatching('fake-answer'));
    }));

    it('should handle incoming answer', async () => {
        await service.startCall('peer1');
        const fakeAnswer = { senderId: 'peer1', sdp: JSON.stringify({ type: 'answer', sdp: 'remote-answer' }) };
        answerSub.next(fakeAnswer);
        await Promise.resolve();
        // Verify via static spy
        expect(MockRTCPeerConnection.setRemoteDescriptionSpy).toHaveBeenCalled();
    });
});
