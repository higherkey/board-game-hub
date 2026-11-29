import { Component, ChangeDetectionStrategy } from '@angular/core';

/** The rules, shown in the room's rules drawer. */
@Component({
    selector: 'app-animal-sounds-rules',
    standalone: true,
    templateUrl: './animal-sounds-rules.component.html',
    changeDetection: ChangeDetectionStrategy.Eager
})
export class AnimalSoundsRulesComponent {}
