import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { BehaviorSubject, of, throwError } from 'rxjs';

import { ProfilePageComponent } from './profile-page.component';
import { AuthResponse, AuthService, Session, User } from '../../../services/auth.service';
import { ToastService } from '../../../shared/services/toast.service';

const DICEBEAR = 'https://api.dicebear.com/9.x/avataaars/svg';

describe('ProfilePageComponent', () => {
  let component: ProfilePageComponent;
  let fixture: ComponentFixture<ProfilePageComponent>;
  let session$: BehaviorSubject<Session | null>;
  let user$: BehaviorSubject<User | null>;
  let auth: jasmine.SpyObj<AuthService>;
  let toast: jasmine.SpyObj<ToastService>;

  const member: User = { id: 'u1', email: 'sam@example.com', displayName: 'Sam' };
  const memberSession: Session = { name: 'Sam', isGuest: false, email: 'sam@example.com' };

  const create = (session: Session | null, user: User | null) => {
    session$.next(session);
    user$.next(user);
    fixture = TestBed.createComponent(ProfilePageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  };

  const page = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const button = (text: string) =>
    Array.from(page().querySelectorAll('button')).find(b => b.textContent?.includes(text));

  beforeEach(async () => {
    session$ = new BehaviorSubject<Session | null>(null);
    user$ = new BehaviorSubject<User | null>(null);
    auth = jasmine.createSpyObj<AuthService>('AuthService', ['updateAvatar'], {
      session$: session$.asObservable(),
      currentUser$: user$.asObservable(),
    });
    toast = jasmine.createSpyObj<ToastService>('ToastService', ['showSuccess', 'showError']);

    await TestBed.configureTestingModule({
      imports: [ProfilePageComponent],
      providers: [
        { provide: AuthService, useValue: auth },
        { provide: ToastService, useValue: toast },
      ],
    }).compileComponents();
  });

  it('sets the page title and shows the loader until a session arrives', () => {
    create(null, null);

    expect(TestBed.inject(Title).getTitle()).toBe('My Profile | Board Game Hub');
    expect(page().textContent).toContain('Loading Profile...');
    expect(page().querySelector('h1')).toBeNull();
  });

  it('shows a member their name, email and the avatar tools', () => {
    create(memberSession, member);

    expect(page().textContent).toContain('Sam');
    expect(page().textContent).toContain('sam@example.com');
    expect(page().textContent).toContain('Customize Avatar');
    expect(component.currentAvatarUrl).toBe(`${DICEBEAR}?seed=Sam`);
    expect(component.hasChanges).toBeFalse();
    expect(button('Save Avatar')?.disabled).toBeTrue();
  });

  it('reads the saved avatar options back into the pickers', () => {
    const saved = `${DICEBEAR}?seed=Sam&top=bob&hairColor=724133&clothing=hoodie&clothesColor=65c9ff&eyes=wink` +
      '&eyebrows=angry&mouth=smile&skinColor=614335&backgroundColor=ffd5dc,b6e3f4';
    create(memberSession, { ...member, avatarUrl: saved });

    expect(component.topOptions[component.selectedTop]).toBe('bob');
    expect(component.hairColorOptions[component.selectedHairColor]).toBe('724133');
    expect(component.clothingOptions[component.selectedClothing]).toBe('hoodie');
    expect(component.clothesColorOptions[component.selectedClothesColor]).toBe('65c9ff');
    expect(component.eyesOptions[component.selectedEyes]).toBe('wink');
    expect(component.eyebrowsOptions[component.selectedEyebrows]).toBe('angry');
    expect(component.mouthOptions[component.selectedMouth]).toBe('smile');
    expect(component.skinColorOptions[component.selectedSkinColor]).toBe('614335');
    expect(component.selectedBgColor).toBe('ffd5dc');
  });

  it('ignores avatars from other hosts, unknown options and bad URLs', () => {
    create(memberSession, member);
    const before = component.selectedTop;

    component.parseAvatarUrl('https://example.com/avatar.svg?top=bob');
    component.parseAvatarUrl(`${DICEBEAR}?top=notAHairStyle`);
    component.parseAvatarUrl('not a url');

    expect(component.selectedTop).toBe(before);
  });

  it('builds a preview URL from every picker and marks it as a change', () => {
    create(memberSession, member);

    component.setSkinColor('614335');
    component.setBgColor('a8e6cf');

    const url = new URL(component.currentAvatarUrl);
    expect(url.searchParams.get('seed')).toBe('Sam');
    expect(url.searchParams.get('skinColor')).toBe('614335');
    expect(url.searchParams.get('backgroundColor')).toBe('a8e6cf');
    expect(url.searchParams.get('top')).toBe(component.topOptions[component.selectedTop]);
    expect(component.hasChanges).toBeTrue();
  });

  it('ignores a skin tone that is not on the palette', () => {
    create(memberSession, member);
    const before = component.selectedSkinColor;

    component.setSkinColor('000000');

    expect(component.selectedSkinColor).toBe(before);
    expect(component.hasChanges).toBeFalse();
  });

  it('randomizes only the part of the avatar asked for', () => {
    create(memberSession, member);
    spyOn(Math, 'random').and.returnValue(0);
    component.selectedTop = 5;
    component.selectedEyes = 5;
    component.selectedClothing = 5;

    component.randomizeHair();
    expect(component.selectedTop).toBe(0);
    expect(component.selectedEyes).toBe(5);
    expect(component.selectedClothing).toBe(5);

    component.randomizeFace();
    expect(component.selectedEyes).toBe(0);
    expect(component.selectedMouth).toBe(0);
    expect(component.selectedClothing).toBe(5);

    component.randomizeClothing();
    expect(component.selectedClothing).toBe(0);
    expect(component.selectedClothesColor).toBe(0);
  });

  it('randomizes the whole avatar from the Randomize button', () => {
    create(memberSession, member);
    spyOn(Math, 'random').and.returnValue(0.99);

    button('Randomize')!.click();

    expect(component.selectedTop).toBe(component.topOptions.length - 1);
    expect(component.selectedSkinColor).toBe(component.skinColorOptions.length - 1);
    expect(component.selectedBgColor).toBe('ffaaa5');
    expect(component.hasChanges).toBeTrue();
  });

  it('saves a changed avatar and confirms it', () => {
    create(memberSession, member);
    auth.updateAvatar.and.returnValue(of({} as AuthResponse));
    component.setBgColor('c0aede');
    const changed = component.currentAvatarUrl;

    component.save();

    expect(auth.updateAvatar).toHaveBeenCalledOnceWith(changed);
    expect(toast.showSuccess).toHaveBeenCalledWith('Avatar updated successfully!');
    expect(component.originalAvatarUrl).toBe(changed);
    expect(component.hasChanges).toBeFalse();
    expect(component.isSaving).toBeFalse();
  });

  it('keeps the change and shows an error when saving fails', () => {
    create(memberSession, member);
    auth.updateAvatar.and.returnValue(throwError(() => new Error('offline')));
    component.setBgColor('c0aede');

    component.save();

    expect(toast.showError).toHaveBeenCalledWith('Failed to update avatar.');
    expect(component.hasChanges).toBeTrue();
    expect(component.isSaving).toBeFalse();
  });

  it('does not save when nothing changed', () => {
    create(memberSession, member);

    component.save();

    expect(auth.updateAvatar).not.toHaveBeenCalled();
  });

  describe('as a guest', () => {
    const guest: Session = { name: 'Guest42', isGuest: true };

    it('shows the guest avatar and the sign-in prompt without the tools', () => {
      create(guest, null);

      expect(component.isGuest).toBeTrue();
      expect(component.currentAvatarUrl).toBe(`${DICEBEAR}?seed=Guest42`);
      expect(page().textContent).toContain('Log in or create an account to customize your avatar.');
      expect(page().textContent).not.toContain('Customize Avatar');
      expect(button('Save Avatar')).toBeUndefined();
    });

    it('uses the avatar a guest already has', () => {
      create({ ...guest, avatarUrl: 'https://example.com/me.svg' }, null);

      expect(component.currentAvatarUrl).toBe('https://example.com/me.svg');
    });

    it('cannot change or save an avatar', () => {
      create(guest, null);
      const before = component.currentAvatarUrl;

      component.randomize();
      component.updatePreview();
      component.save();

      expect(component.currentAvatarUrl).toBe(before);
      expect(auth.updateAvatar).not.toHaveBeenCalled();
    });
  });

  it('stops listening once destroyed', () => {
    create(memberSession, member);
    fixture.destroy();

    user$.next({ ...member, displayName: 'Changed' });

    expect(component.user?.displayName).toBe('Sam');
  });
});
