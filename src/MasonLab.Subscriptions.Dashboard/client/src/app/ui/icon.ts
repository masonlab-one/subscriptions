import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { IconName, IconShape, icons } from './icons';

/** A 24-unit line icon drawn in the current text color; decorative, so name its button or link instead. */
@Component({
  selector: 'sd-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0', 'aria-hidden': 'true' },
  template: `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"
         [attr.width]="size()" [attr.height]="size()" focusable="false">
      @for (shape of shapes(); track $index) {
        @switch (shape[0]) {
          @case ('path') { <path [attr.d]="shape[1]['d']" /> }
          @case ('circle') { <circle [attr.cx]="shape[1]['cx']" [attr.cy]="shape[1]['cy']" [attr.r]="shape[1]['r']" /> }
          @case ('line') { <line [attr.x1]="shape[1]['x1']" [attr.y1]="shape[1]['y1']" [attr.x2]="shape[1]['x2']" [attr.y2]="shape[1]['y2']" /> }
          @case ('rect') {
            <rect [attr.x]="shape[1]['x']" [attr.y]="shape[1]['y']" [attr.width]="shape[1]['width']" [attr.height]="shape[1]['height']"
                  [attr.rx]="shape[1]['rx']" [attr.ry]="shape[1]['ry']" />
          }
        }
      }
    </svg>
  `,
})
export class Icon {
  readonly name = input.required<IconName>();
  readonly size = input(16);

  protected readonly shapes = computed((): readonly IconShape[] => icons[this.name()]);
}
