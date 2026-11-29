import { ChangeDetectionStrategy, Component } from '@angular/core';
import { BINGO_SHAPES, BingoShape } from '../picture-bingo.models';

/** Picture Bingo's rules, matching PictureBingoGameService. Shown in the rules drawer and on the Table. */
@Component({
    selector: 'app-picture-bingo-rules',
    standalone: true,
    templateUrl: './picture-bingo-rules.component.html',
    styleUrls: ['./picture-bingo-rules.component.scss'],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class PictureBingoRulesComponent {
    protected readonly shapes = (['Line', 'Corners', 'BigX'] as BingoShape[]).map(key => BINGO_SHAPES[key]);
}
