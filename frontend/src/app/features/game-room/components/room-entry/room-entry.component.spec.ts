import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RoomEntryComponent } from './room-entry.component';
import { ToastService } from '../../../../shared/services/toast.service';
import { FormsModule } from '@angular/forms';
import { DeviceService } from '../../../../services/device.service';

describe('RoomEntryComponent', () => {
  let component: RoomEntryComponent;
  let fixture: ComponentFixture<RoomEntryComponent>;
  let toastServiceSpy: jasmine.SpyObj<ToastService>;

  beforeEach(async () => {
    toastServiceSpy = jasmine.createSpyObj('ToastService', ['showError']);

    await TestBed.configureTestingModule({
      imports: [RoomEntryComponent, FormsModule],
      providers: [
        provideRouter([]),
        { provide: ToastService, useValue: toastServiceSpy }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(RoomEntryComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should not emit submitEntry when name is empty and show error', fakeAsync(() => {
    const spy = jasmine.createSpy('submitEntry');
    const focusSpy = spyOn(component.playerNameInput.nativeElement, 'focus');
    
    component.submitEntry.subscribe(spy);
    component.promptPlayerName = '';
    
    component.onSubmit();
    
    expect(spy).not.toHaveBeenCalled();
    expect(toastServiceSpy.showError).toHaveBeenCalledWith('Please enter a display name to continue.');
    expect(component.showNameError).toBeTrue();
    
    tick(); // for setTimeout
    expect(focusSpy).toHaveBeenCalled();
  }));

  it('should not emit submitEntry when joinType is not selected', () => {
    const spy = jasmine.createSpy('submitEntry');
    component.submitEntry.subscribe(spy);
    component.promptPlayerName = 'TestUser';
    component.joinType = null;
    
    component.onSubmit();
    
    expect(spy).not.toHaveBeenCalled();
    expect(toastServiceSpy.showError).toHaveBeenCalledWith('Please select whether you are joining as a Player or a Table.');
  });

  it('should emit submitEntry with valid data', () => {
    const emitted: any[] = [];
    component.submitEntry.subscribe((v) => emitted.push(v));
    component.promptPlayerName = 'TestUser';
    component.joinType = 'player';
    component.isPublic = false;
    
    component.onSubmit();
    
    expect(emitted.length).toBe(1);
    expect(emitted[0].name).toBe('TestUser');
    expect(emitted[0].joinType).toBe('player');
    expect(emitted[0].isPublic).toBeFalse();
  });

  it('should emit login when goToLogin is called', () => {
    const spy = jasmine.createSpy('login');
    component.login.subscribe(spy);
    component.goToLogin();
    expect(spy).toHaveBeenCalled();
  });

  describe('join default', () => {
    const IPAD_UA = 'Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1';

    beforeEach(() => localStorage.removeItem('bgh_preferred_role'));
    afterEach(() => localStorage.removeItem('bgh_preferred_role'));

    it('joins a tablet as the Table with the tablet layout, even though it is narrow', () => {
      const device = TestBed.inject(DeviceService);
      spyOnProperty(device, 'isMobileValue').and.returnValue(true);
      spyOnProperty(navigator, 'userAgent', 'get').and.returnValue(IPAD_UA);
      spyOnProperty(navigator, 'maxTouchPoints', 'get').and.returnValue(5);
      const tablet = TestBed.createComponent(RoomEntryComponent);
      tablet.detectChanges();
      expect(tablet.componentInstance.joinType).toBe('table');
      expect(tablet.componentInstance.tableLayout).toBe('tablet');
    });

    it('starts with the role the player chose last time on this device', () => {
      localStorage.setItem('bgh_preferred_role', 'player');
      const device = TestBed.inject(DeviceService);
      spyOnProperty(device, 'isMobileValue').and.returnValue(false);
      const again = TestBed.createComponent(RoomEntryComponent);
      again.detectChanges();
      expect(again.componentInstance.joinType).toBe('player');
    });

    it('joins a phone as a Player', () => {
      const device = TestBed.inject(DeviceService);
      spyOnProperty(device, 'isMobileValue').and.returnValue(true);
      const phone = TestBed.createComponent(RoomEntryComponent);
      phone.detectChanges();
      expect(phone.componentInstance.joinType).toBe('player');
    });
  });

  describe('table layout', () => {
    afterEach(() => localStorage.removeItem('bgh_table_layout'));

    it('offers the layout choice only when joining as a Table', () => {
      component.joinType = 'player';
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('#layoutTablet')).toBeNull();

      component.joinType = 'table';
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('#layoutTablet')).not.toBeNull();
      expect(fixture.nativeElement.querySelector('#layoutScreen')).not.toBeNull();
    });

    it('submits the chosen tablet layout with a Table entry', fakeAsync(() => {
      const spy = jasmine.createSpy('submitEntry');
      component.submitEntry.subscribe(spy);
      component.promptPlayerName = 'Sam';
      component.joinType = 'table';
      component.tableLayout = 'tablet';
      component.onSubmit();
      tick();
      expect(spy).toHaveBeenCalledWith(jasmine.objectContaining({ joinType: 'table', tableLayout: 'tablet' }));
    }));

    it('remembers the layout the player last chose', () => {
      localStorage.setItem('bgh_table_layout', 'tablet');
      const fresh = TestBed.createComponent(RoomEntryComponent);
      fresh.detectChanges();
      expect(fresh.componentInstance.tableLayout).toBe('tablet');
    });
  });
});
