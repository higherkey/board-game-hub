import { TableLayout } from './table-hand.types';

export const TABLE_LAYOUT_STORAGE_KEY = 'bgh_table_layout';
export const PREFERRED_ROLE_STORAGE_KEY = 'bgh_preferred_role';

/**
 * Whether a browser is running on a tablet. iPadOS 13+ reports a desktop Mac user agent, so a
 * Mac with touch points is treated as an iPad.
 */
export function isTabletUserAgent(userAgent: string, maxTouchPoints = 0): boolean {
  if (/iPad/i.test(userAgent)) return true;
  if (/Macintosh/i.test(userAgent) && maxTouchPoints > 1) return true;
  return /Android/i.test(userAgent) && !/Mobile/i.test(userAgent);
}

/** Whether this browser is on a tablet, whatever its width. */
export function isTabletDevice(): boolean {
  if (typeof navigator === 'undefined') return false;
  return isTabletUserAgent(navigator.userAgent, navigator.maxTouchPoints);
}

/** The layout a Table starts with when the player has not chosen one yet. */
export function defaultTableLayout(): TableLayout {
  return isTabletDevice() ? 'tablet' : 'screen';
}

/** The join role a device starts with: a phone joins as a Player, and a tablet or a laptop as the Table. */
export function joinsAsTableByDefault(isMobile: boolean, isTablet: boolean = isTabletDevice()): boolean {
  return !isMobile || isTablet;
}

/** The join role chosen on this device last time, or null. Storage can be blocked, so it never throws. */
export function readPreferredRole(): 'player' | 'table' | null {
  try {
    const stored = typeof localStorage === 'undefined' ? null : localStorage.getItem(PREFERRED_ROLE_STORAGE_KEY);
    return stored === 'player' || stored === 'table' ? stored : null;
  } catch {
    return null;
  }
}

/** The layout chosen on this device last time, or null. Storage can be blocked, so it never throws. */
export function readTableLayout(): TableLayout | null {
  try {
    const stored = typeof localStorage === 'undefined' ? null : localStorage.getItem(TABLE_LAYOUT_STORAGE_KEY);
    return stored === 'screen' || stored === 'tablet' ? stored : null;
  } catch {
    return null;
  }
}

/** Remember the layout for next time. If storage is blocked the choice just lasts this visit. */
export function writeTableLayout(layout: TableLayout): void {
  try {
    if (typeof localStorage !== 'undefined') localStorage.setItem(TABLE_LAYOUT_STORAGE_KEY, layout);
  } catch {
    // Private windows and blocked storage: nothing to persist.
  }
}
