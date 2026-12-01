import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { SwUpdate } from '@angular/service-worker';
import { filter } from 'rxjs';
import { ToastService } from '../../shared/services/toast.service';
import { LoggerService } from './logger.service';

/** Routes where a page reload would drop the player out of a live room. */
const LIVE_GAME_ROUTE = /^\/game\//;
/** Marks that this tab already removed a worker whose update failed, so it never loops. */
const RECOVERY_KEY = 'bgh_sw_recovered';

/**
 * Applies new service-worker versions without interrupting play.
 *
 * The worker keeps serving the version it cached until the page reloads onto a
 * newer one, so a reload alone could leave someone on an old build. A downloaded
 * update is applied as soon as the player is outside a game room and no editable
 * field is focused. Navigation and tab visibility changes give a deferred update
 * another chance to apply.
 *
 * If a new version fails to install (for example, a file the host served does not
 * match the build's hash), the worker would keep serving the old build forever, so
 * outside a game the worker is removed once per tab session and the page reloads
 * from the network.
 */
@Injectable({ providedIn: 'root' })
export class AppUpdateService {
    private readonly swUpdate = inject(SwUpdate);
    private readonly router = inject(Router);
    private readonly document = inject(DOCUMENT);
    private readonly toast = inject(ToastService);
    private readonly logger = inject(LoggerService);
    private readonly destroyRef = inject(DestroyRef);

    private pendingAction: 'reload' | 'recover' | null = null;
    private recovering = false;
    private started = false;

    init(): void {
        if (this.started || !this.swUpdate.isEnabled) return;
        this.started = true;

        this.swUpdate.versionUpdates
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe(event => {
                switch (event.type) {
                    case 'VERSION_READY':
                        this.logger.info(`[AppUpdate] Version ${event.latestVersion.hash} ready`);
                        this.pendingAction = 'reload';
                        this.applyIfSafe(this.router.url);
                        break;
                    case 'VERSION_INSTALLATION_FAILED':
                        this.logger.warn(`[AppUpdate] Failed to install ${event.version.hash}: ${event.error}`);
                        this.pendingAction ??= 'recover';
                        this.applyIfSafe(this.router.url);
                        break;
                }
            });

        // The cached app can no longer load its own files (e.g. the browser evicted them).
        this.swUpdate.unrecoverable
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe(event => {
                this.logger.error(`[AppUpdate] Unrecoverable state: ${event.reason}`);
                if (this.isLiveGame(this.router.url)) {
                    this.toast.show('The app needs to reload. Finish this game, then refresh.', 'warning', 0);
                } else {
                    this.pendingAction = 'reload';
                    this.applyIfSafe(this.router.url);
                }
            });

        this.router.events
            .pipe(
                filter((e): e is NavigationEnd => e instanceof NavigationEnd),
                takeUntilDestroyed(this.destroyRef)
            )
            .subscribe(e => this.applyIfSafe(e.urlAfterRedirects));

        // Installed PWAs are often resumed rather than relaunched, so check when they come back.
        const onVisible = () => {
            if (this.document.visibilityState !== 'visible') return;
            this.applyIfSafe(this.router.url);
            this.checkForUpdate();
        };
        this.document.addEventListener('visibilitychange', onVisible);
        this.destroyRef.onDestroy(() => this.document.removeEventListener('visibilitychange', onVisible));

        // Look for a newer build as soon as the app starts, not only when the worker next checks.
        this.checkForUpdate();
    }

    private applyIfSafe(url: string): void {
        if (!this.pendingAction || this.recovering || this.isLiveGame(url) || this.isTyping()) return;

        const action = this.pendingAction;
        this.pendingAction = null;
        if (action === 'recover') {
            void this.recoverFromFailedInstall();
        } else {
            this.reload();
        }
    }

    private checkForUpdate(): void {
        this.swUpdate.checkForUpdate().catch(err => this.logger.warn('[AppUpdate] Update check failed', err));
    }

    private isLiveGame(url: string): boolean {
        return LIVE_GAME_ROUTE.test(url);
    }

    /** A focused text field may hold a half-typed room code or form, which a reload would wipe. */
    private isTyping(): boolean {
        const active = this.document.activeElement;
        return !!active && (active.tagName === 'INPUT' || active.tagName === 'TEXTAREA' ||
            active.tagName === 'SELECT' || (active as HTMLElement).isContentEditable);
    }

    private async recoverFromFailedInstall(): Promise<void> {
        try {
            const storage = this.document.defaultView?.sessionStorage;
            const workers = this.document.defaultView?.navigator.serviceWorker;
            if (!workers || storage?.getItem(RECOVERY_KEY)) return;
            storage?.setItem(RECOVERY_KEY, '1');
            this.recovering = true;
            const registrations = await workers.getRegistrations();
            await Promise.all(registrations.map(r => r.unregister()));
            this.pendingAction = 'reload';
        } catch (err) {
            this.logger.warn('[AppUpdate] Could not remove the failed service worker', err);
        } finally {
            this.recovering = false;
            this.applyIfSafe(this.router.url);
        }
    }

    protected reload(): void {
        this.document.location.reload();
    }
}
