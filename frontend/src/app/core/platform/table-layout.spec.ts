import {
  PREFERRED_ROLE_STORAGE_KEY,
  TABLE_LAYOUT_STORAGE_KEY,
  isTabletUserAgent,
  joinsAsTableByDefault,
  readPreferredRole,
  readTableLayout,
  writeTableLayout
} from './table-layout';

const IPAD_UA = 'Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1';
const IPADOS_DESKTOP_UA = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15';
const MAC_UA = IPADOS_DESKTOP_UA;
const WINDOWS_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36';
const ANDROID_PHONE_UA = 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36';
const ANDROID_TABLET_UA = 'Mozilla/5.0 (Linux; Android 14; SM-X710) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36';

describe('isTabletUserAgent', () => {
  it('treats an iPad as a tablet', () => {
    expect(isTabletUserAgent(IPAD_UA, 5)).toBeTrue();
  });

  it('treats an iPad in desktop-site mode as a tablet via its touch points', () => {
    expect(isTabletUserAgent(IPADOS_DESKTOP_UA, 5)).toBeTrue();
  });

  it('does not treat a Mac without touch as a tablet', () => {
    expect(isTabletUserAgent(MAC_UA, 0)).toBeFalse();
  });

  it('treats an Android tablet as a tablet and an Android phone as not', () => {
    expect(isTabletUserAgent(ANDROID_TABLET_UA, 5)).toBeTrue();
    expect(isTabletUserAgent(ANDROID_PHONE_UA, 5)).toBeFalse();
  });

  it('does not treat a Windows laptop as a tablet', () => {
    expect(isTabletUserAgent(WINDOWS_UA, 0)).toBeFalse();
  });
});

describe('joinsAsTableByDefault', () => {
  it('joins a phone as a Player', () => {
    expect(joinsAsTableByDefault(true, false)).toBeFalse();
  });

  it('joins a tablet as the Table, even though it is narrow enough to count as mobile', () => {
    expect(joinsAsTableByDefault(true, true)).toBeTrue();
  });

  it('joins a laptop or wall screen as the Table', () => {
    expect(joinsAsTableByDefault(false, false)).toBeTrue();
  });
});

describe('preferred join role storage', () => {
  afterEach(() => localStorage.removeItem(PREFERRED_ROLE_STORAGE_KEY));

  it('reads back the role chosen last time', () => {
    localStorage.setItem(PREFERRED_ROLE_STORAGE_KEY, 'player');
    expect(readPreferredRole()).toBe('player');
    localStorage.setItem(PREFERRED_ROLE_STORAGE_KEY, 'table');
    expect(readPreferredRole()).toBe('table');
  });

  it('ignores a stored value that is not a known role', () => {
    localStorage.setItem(PREFERRED_ROLE_STORAGE_KEY, 'host');
    expect(readPreferredRole()).toBeNull();
  });

  it('returns null and does not throw when storage is blocked', () => {
    spyOn(Storage.prototype, 'getItem').and.throwError('blocked');
    expect(readPreferredRole()).toBeNull();
  });
});

describe('table layout storage', () => {
  afterEach(() => localStorage.removeItem(TABLE_LAYOUT_STORAGE_KEY));

  it('remembers the layout chosen on this device', () => {
    writeTableLayout('tablet');
    expect(readTableLayout()).toBe('tablet');
    writeTableLayout('screen');
    expect(readTableLayout()).toBe('screen');
  });

  it('ignores a stored value that is not a known layout', () => {
    localStorage.setItem(TABLE_LAYOUT_STORAGE_KEY, 'projector');
    expect(readTableLayout()).toBeNull();
  });

  it('returns null and does not throw when storage is blocked', () => {
    spyOn(Storage.prototype, 'getItem').and.throwError('blocked');
    spyOn(Storage.prototype, 'setItem').and.throwError('blocked');
    expect(readTableLayout()).toBeNull();
    expect(() => writeTableLayout('tablet')).not.toThrow();
  });
});
