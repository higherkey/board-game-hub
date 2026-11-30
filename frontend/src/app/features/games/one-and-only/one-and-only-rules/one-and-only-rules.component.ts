import { ChangeDetectionStrategy, Component } from '@angular/core';

/** One & Only's rules, matching OneAndOnlyService. Shown in the room's rules drawer. */
@Component({
  selector: 'app-one-and-only-rules',
  standalone: true,
  templateUrl: './one-and-only-rules.component.html',
  styleUrls: ['./one-and-only-rules.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class OneAndOnlyRulesComponent { }
