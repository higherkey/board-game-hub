import { TestBed } from '@angular/core/testing';
import { NavigationEnd, Router } from '@angular/router';
import { SwUpdate, UnrecoverableStateEvent, VersionEvent } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { ToastService } from '../../shared/services/toast.service';
import { AppUpdateService } from './app-update.service';
import { LoggerService } from './logger.service';

describe('AppUpdateService', () => {
    let service: AppUpdateService;
    let versionUpdates: Subject<VersionEvent>;
    let unrecoverable: Subject<UnrecoverableStateEvent>;
    let routerEvents: Subject<unknown>;
    let router: { url: string; events: Subject<unknown> };
    let toast: jasmine.SpyObj<ToastService>;
    let reloadSpy: jasmine.Spy;

    const versionReady = (): VersionEvent => ({
        type: 'VERSION_READY',
        currentVersion: { hash: 'old' },
        latestVersion: { hash: 'new' }
    });

    const navigateTo = (url: string) => {
        router.url = url;
        routerEvents.next(new NavigationEnd(1, url, url));
    };

    function focusInput(): HTMLInputElement {
        const input = document.createElement('input');
        input.setAttribute('data-test-input', '');
        document.body.appendChild(input);
        input.focus();
        return input;
    }

    function setup(isEnabled = true) {
        versionUpdates = new Subject<VersionEvent>();
        unrecoverable = new Subject<UnrecoverableStateEvent>();
        routerEvents = new Subject<unknown>();
        router = { url: '/', events: routerEvents };
        toast = jasmine.createSpyObj<ToastService>('ToastService', ['show']);

        TestBed.configureTestingModule({
            providers: [
                AppUpdateService,
                {
                    provide: SwUpdate,
                    useValue: {
                        isEnabled,
                        versionUpdates,
                        unrecoverable,
                        checkForUpdate: jasmine.createSpy('checkForUpdate').and.resolveTo(false)
                    }
                },
                { provide: Router, useValue: router },
                { provide: ToastService, useValue: toast },
                { provide: LoggerService, useValue: jasmine.createSpyObj('LoggerService', ['info', 'warn', 'error', 'debug']) }
            ]
        });
        service = TestBed.inject(AppUpdateService);
        reloadSpy = spyOn<any>(service, 'reload');
        service.init();
    }

    it('does nothing when the service worker is disabled', () => {
        setup(false);
        versionUpdates.next(versionReady());
        navigateTo('/shelf');
        expect(reloadSpy).not.toHaveBeenCalled();
    });

    afterEach(() => {
        sessionStorage.removeItem('bgh_sw_recovered');
        document.querySelectorAll('[data-test-input]').forEach(el => el.remove());
    });

    it('checks for a newer build as soon as it starts', () => {
        setup();
        expect(TestBed.inject(SwUpdate).checkForUpdate).toHaveBeenCalled();
    });

    it('applies a ready update straight away outside a game room', () => {
        setup();
        router.url = '/play';
        versionUpdates.next(versionReady());
        expect(reloadSpy).toHaveBeenCalledTimes(1);

        navigateTo('/shelf');
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('waits for a navigation with no focused field before applying a held update', () => {
        setup();
        router.url = '/shelf';
        const input = focusInput();
        versionUpdates.next(versionReady());
        expect(reloadSpy).not.toHaveBeenCalled();

        navigateTo('/shelf?sort=name');
        expect(reloadSpy).not.toHaveBeenCalled();
        input.blur();
        navigateTo('/game/ABCD');
        expect(reloadSpy).not.toHaveBeenCalled();
        navigateTo('/shelf');
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('keeps a ready update pending when the tab comes back with an input still focused', () => {
        setup();
        const input = focusInput();
        versionUpdates.next(versionReady());

        const visibility = spyOnProperty(document, 'visibilityState').and.returnValue('hidden');
        document.dispatchEvent(new Event('visibilitychange'));
        visibility.and.returnValue('visible');
        document.dispatchEvent(new Event('visibilitychange'));
        expect(reloadSpy).not.toHaveBeenCalled();

        input.blur();
        document.dispatchEvent(new Event('visibilitychange'));
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('applies a held update when the tab comes back into view', () => {
        setup();
        router.url = '/game/ABCD';
        versionUpdates.next(versionReady());
        expect(reloadSpy).not.toHaveBeenCalled();

        router.url = '/';
        spyOnProperty(document, 'visibilityState').and.returnValue('visible');
        document.dispatchEvent(new Event('visibilitychange'));
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('never reloads inside a live game room', () => {
        setup();
        router.url = '/game/ABCD';
        versionUpdates.next(versionReady());
        navigateTo('/game/ABCD');
        expect(reloadSpy).not.toHaveBeenCalled();

        navigateTo('/play');
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    const installFailed = (): VersionEvent => ({
        type: 'VERSION_INSTALLATION_FAILED', version: { hash: 'new' }, error: 'Hash mismatch'
    });
    const settle = () => new Promise(resolve => setTimeout(resolve));

    it('removes a worker whose update failed and reloads, once per tab session', async () => {
        setup();
        const unregister = jasmine.createSpy('unregister').and.resolveTo(true);
        spyOn(navigator.serviceWorker, 'getRegistrations').and.resolveTo([{ unregister } as unknown as ServiceWorkerRegistration]);
        versionUpdates.next(installFailed());
        await settle();
        expect(unregister).toHaveBeenCalledTimes(1);
        expect(reloadSpy).toHaveBeenCalledTimes(1);

        versionUpdates.next(installFailed());
        await settle();
        expect(unregister).toHaveBeenCalledTimes(1);
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('leaves a failed update alone during a live game', async () => {
        setup();
        router.url = '/game/ABCD';
        const getRegistrations = spyOn(navigator.serviceWorker, 'getRegistrations').and.resolveTo([]);
        versionUpdates.next(installFailed());
        await settle();
        expect(getRegistrations).not.toHaveBeenCalled();
        expect(reloadSpy).not.toHaveBeenCalled();
    });

    it('defers failed installation recovery while an input is focused', async () => {
        setup();
        const input = focusInput();
        const getRegistrations = spyOn(navigator.serviceWorker, 'getRegistrations').and.resolveTo([]);
        versionUpdates.next(installFailed());
        expect(getRegistrations).not.toHaveBeenCalled();

        input.blur();
        navigateTo('/shelf');
        await settle();
        expect(getRegistrations).toHaveBeenCalledTimes(1);
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('waits to reload if a field gains focus while the worker is being removed', async () => {
        setup();
        spyOn(navigator.serviceWorker, 'getRegistrations').and.resolveTo([]);
        versionUpdates.next(installFailed());
        const input = focusInput();
        await settle();
        expect(reloadSpy).not.toHaveBeenCalled();

        input.blur();
        navigateTo('/shelf');
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('does not reload on navigation when no update is pending', () => {
        setup();
        navigateTo('/shelf');
        expect(reloadSpy).not.toHaveBeenCalled();
    });

    it('reloads immediately on an unrecoverable state outside a game', () => {
        setup();
        router.url = '/shelf';
        unrecoverable.next({ type: 'UNRECOVERABLE_STATE', reason: 'evicted' });
        expect(reloadSpy).toHaveBeenCalled();
    });

    it('waits to reload on an unrecoverable state while an input is focused', () => {
        setup();
        const input = focusInput();
        unrecoverable.next({ type: 'UNRECOVERABLE_STATE', reason: 'evicted' });
        expect(reloadSpy).not.toHaveBeenCalled();

        input.blur();
        navigateTo('/shelf');
        expect(reloadSpy).toHaveBeenCalledTimes(1);
    });

    it('asks the player to refresh later on an unrecoverable state mid-game', () => {
        setup();
        router.url = '/game/ABCD';
        unrecoverable.next({ type: 'UNRECOVERABLE_STATE', reason: 'evicted' });
        expect(reloadSpy).not.toHaveBeenCalled();
        expect(toast.show).toHaveBeenCalledWith(jasmine.any(String), 'warning', 0);
    });
});
