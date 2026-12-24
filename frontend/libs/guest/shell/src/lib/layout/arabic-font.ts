import { DOCUMENT } from '@angular/common';
import { effect, inject, Injectable } from '@angular/core';
import { LanguageService } from '@hos/shared/i18n';

/**
 * Q19: IBM Plex Sans Arabic is loaded only when the guest reads Arabic — its stylesheet (`/fonts/arabic.css`, from
 * `@fontsource/ibm-plex-sans-arabic`) is added on first use, so no other language downloads it.
 */
@Injectable({ providedIn: 'root' })
export class ArabicFont {
  private readonly document = inject(DOCUMENT);
  private loaded = false;

  constructor() {
    const language = inject(LanguageService);
    effect(() => {
      if (language.current() === 'ar') {
        this.load();
      }
    });
  }

  private load(): void {
    if (this.loaded) {
      return;
    }
    this.loaded = true;
    const link = this.document.createElement('link');
    link.rel = 'stylesheet';
    link.href = '/fonts/arabic.css';
    link.dataset['font'] = 'arabic';
    this.document.head.appendChild(link);
  }
}
