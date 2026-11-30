import { ChangeDetectionStrategy, Component } from '@angular/core';

/** Pictophone's rules, matching PictophoneService. Shown in the room's rules drawer. */
@Component({
    selector: 'app-pictophone-rules',
    standalone: true,
    templateUrl: './pictophone-rules.component.html',
    styleUrls: ['./pictophone-rules.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class PictophoneRulesComponent { }
