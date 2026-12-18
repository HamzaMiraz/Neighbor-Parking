import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Icon } from '../../shared/icon';

@Component({
  selector: 'np-not-found-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon],
  template: `
    <div class="page page-narrow">
      <div class="empty">
        <div class="empty-icon"><np-icon name="noParking" /></div>
        <span class="eyebrow">404</span>
        <h1>No spot at this address</h1>
        <p>The page you're looking for doesn't exist, or you don't have access to it.</p>
        <a class="btn primary" routerLink="/">Back to dashboard</a>
      </div>
    </div>
  `,
})
export class NotFoundPage {}
