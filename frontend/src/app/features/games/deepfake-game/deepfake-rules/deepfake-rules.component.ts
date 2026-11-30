import { ChangeDetectionStrategy, Component } from '@angular/core';

/** Deepfake's rules, matching DeepfakeGameService. Shown in the room's rules drawer. */
@Component({
  selector: 'app-deepfake-rules',
  standalone: true,
  templateUrl: './deepfake-rules.component.html',
  styleUrls: ['./deepfake-rules.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class DeepfakeRulesComponent {}
