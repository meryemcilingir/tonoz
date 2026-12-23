import { TestBed } from '@angular/core/testing';
import { Meta, Title } from '@angular/platform-browser';
import { PRODUCT_DEMO_ORIGIN, PRODUCT_NAME, PRODUCT_SITE_URL, SOURCE_REPOSITORY_URL } from '@hos/shared/util';
import { App } from './app';
import { LANDING_CONFIG, LandingConfig } from './landing.config';
import { LANDING_SETTINGS } from './landing.settings';
import { LANDING_SETTINGS as PAGES_SETTINGS } from './landing.settings.pages';

const defaults: LandingConfig = { demoUrl: null, staffSignInUrl: '/login', linkedInUrl: null };

function render(config: LandingConfig = defaults) {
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
    const element = render({ ...defaults, demoUrl: 'https://demo.example.test/demo' });

    const link = [...element.querySelectorAll('a')].find((a) => a.textContent?.trim() === 'Try the live demo');
    expect(link?.getAttribute('href')).toBe('https://demo.example.test/demo');
    expect(element.querySelector('button.button-primary')).toBeNull();
  });

  it('the_staff_sign_in_link_is_shown_only_where_a_staff_app_is_deployed', () => {
    const signIn = (element: HTMLElement) =>
      [...element.querySelectorAll('a')].find((a) => a.textContent?.trim() === 'Staff sign-in');

    expect(signIn(render())?.getAttribute('href')).toBe('/login');

    TestBed.resetTestingModule();
    expect(signIn(render({ ...defaults, staffSignInUrl: null }))).toBeUndefined();
  });

  it('the_settings_of_both_builds_keep_the_demo_coming_soon_and_pages_has_no_sign_in', () => {
    expect(LANDING_SETTINGS).toEqual({ demoUrl: null, staffSignInUrl: '/login', linkedInUrl: null });
    expect(PAGES_SETTINGS).toEqual({ demoUrl: null, staffSignInUrl: null, linkedInUrl: null });
    expect(PRODUCT_DEMO_ORIGIN).toBe(PRODUCT_SITE_URL.replace('https://', 'https://demo.'));
  });

  it('links_the_source_and_shows_linkedin_only_when_set', () => {
    const without = render();
    expect(without.querySelector(`a[href="${SOURCE_REPOSITORY_URL}"]`)?.textContent?.trim()).toBe(
      'View source on GitHub',
    );
    expect([...without.querySelectorAll('a')].some((a) => a.textContent?.trim() === 'LinkedIn')).toBe(false);

    TestBed.resetTestingModule();
    const withProfile = render({ ...defaults, linkedInUrl: 'https://www.linkedin.com/in/example' });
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
  it('the_product_video_is_self_hosted_loads_nothing_until_played_and_has_captions', () => {
    const element = render();

    const video = element.querySelector('video');
    expect(video?.getAttribute('preload')).toBe('none');
    expect(video?.hasAttribute('controls')).toBe(true);
    expect(video?.hasAttribute('muted')).toBe(true);
    expect(video?.getAttribute('poster')).toBe('/video/product-video-poster.webp');
    expect(video?.getAttribute('width')).toBe('1280');
    expect(video?.getAttribute('height')).toBe('720');
    expect(video?.querySelector('source')?.getAttribute('src')).toBe('/video/product-video.mp4');
    expect(video?.querySelector('source')?.getAttribute('type')).toBe('video/mp4');
    const track = video?.querySelector('track');
    expect(track?.getAttribute('kind')).toBe('captions');
    expect(track?.getAttribute('src')).toBe('/video/product-video.en.vtt');
    expect(track?.getAttribute('srclang')).toBe('en');
    expect(video?.getAttribute('aria-label')).toContain(PRODUCT_NAME);
  });

  it('whats_next_lists_the_coming_releases_one_line_each_without_dates', () => {
    const element = render();

    const items = [...element.querySelectorAll('#next li')];
    expect(items.map((item) => item.querySelector('.next-version')?.textContent?.trim())).toEqual([
      'v0.2',
      'v0.3',
      'v0.4',
      'v1.0',
    ]);
    const releases = items.map((item) => item.textContent ?? '');
    for (const text of releases) {
      expect(text).not.toMatch(
        /\b(20\d\d|week|Q[1-4]|January|February|March|April|May|June|July|August|September|October|November|December)\b/i,
      );
    }
    expect(element.querySelector('#next a')?.getAttribute('href')).toBe(
      `${SOURCE_REPOSITORY_URL}/blob/main/docs/05-delivery/roadmap.md`,
    );
  });
});
