import { TestBed } from '@angular/core/testing';
import { Meta, Title } from '@angular/platform-browser';
import { PRODUCT_NAME, PRODUCT_SITE_URL, SOURCE_REPOSITORY_URL } from '@hos/shared/util';
import { App } from './app';
import { LANDING_CONFIG, LandingConfig } from './landing.config';

function render(config: LandingConfig = { demoUrl: null, linkedInUrl: null }) {
  TestBed.configureTestingModule({ imports: [App], providers: [{ provide: LANDING_CONFIG, useValue: config }] });
  const fixture = TestBed.createComponent(App);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('Landing page', () => {
  it('names_the_product_in_the_head', () => {
    render();
    const meta = TestBed.inject(Meta);

    expect(TestBed.inject(Title).getTitle()).toBe(`${PRODUCT_NAME} — Live operations for independent hotels`);
    expect(meta.getTag('name="description"')?.content).toContain(PRODUCT_NAME);
    expect(meta.getTag('property="og:site_name"')?.content).toBe(PRODUCT_NAME);
    expect(meta.getTag('property="og:image"')?.content).toBe(`${PRODUCT_SITE_URL}/og-image.png`);
    expect(document.head.querySelector('link[rel="canonical"]')?.getAttribute('href')).toBe(`${PRODUCT_SITE_URL}/`);
  });

  it('without_a_demo_url_the_demo_button_says_coming_soon_and_is_disabled', () => {
    const element = render();

    const button = element.querySelector<HTMLButtonElement>('button.button-primary');
    expect(button?.textContent?.trim()).toBe('Live demo coming soon');
    expect(button?.disabled).toBe(true);
    expect([...element.querySelectorAll('a')].some((link) => link.textContent?.includes('Try the live demo'))).toBe(
      false,
    );
  });

  it('with_a_demo_url_the_demo_button_links_to_it', () => {
    const element = render({ demoUrl: 'https://demo.example.test/demo', linkedInUrl: null });

    const link = [...element.querySelectorAll('a')].find((a) => a.textContent?.trim() === 'Try the live demo');
    expect(link?.getAttribute('href')).toBe('https://demo.example.test/demo');
    expect(element.querySelector('button.button-primary')).toBeNull();
  });

  it('links_the_source_and_shows_linkedin_only_when_set', () => {
    const without = render();
    expect(without.querySelector(`a[href="${SOURCE_REPOSITORY_URL}"]`)?.textContent?.trim()).toBe(
      'View source on GitHub',
    );
    expect([...without.querySelectorAll('a')].some((a) => a.textContent?.trim() === 'LinkedIn')).toBe(false);

    TestBed.resetTestingModule();
    const withProfile = render({ demoUrl: null, linkedInUrl: 'https://www.linkedin.com/in/example' });
    const linkedIn = [...withProfile.querySelectorAll('a')].find((a) => a.textContent?.trim() === 'LinkedIn');
    expect(linkedIn?.getAttribute('href')).toBe('https://www.linkedin.com/in/example');
  });

  it('every_image_has_a_text_alternative_and_headings_do_not_skip_a_level', () => {
    const element = render();

    const images = [...element.querySelectorAll('img')];
    expect(images.length).toBe(4);
    for (const image of images) {
      expect(image.getAttribute('alt')?.length).toBeGreaterThan(20);
    }
    const levels = [...element.querySelectorAll('h1, h2, h3')].map((heading) => Number(heading.tagName[1]));
    expect(levels[0]).toBe(1);
    levels.slice(1).forEach((level, index) => expect(level - (levels[index] ?? 0)).toBeLessThanOrEqual(1));
  });
});
