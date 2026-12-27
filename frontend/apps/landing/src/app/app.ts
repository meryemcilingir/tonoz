import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Meta, MetaDefinition, Title } from '@angular/platform-browser';
import { PRODUCT_NAME, PRODUCT_SITE_URL, SOURCE_REPOSITORY_URL, productTitle } from '@hos/shared/util';
import { LANDING_CONFIG } from './landing.config';

/** A product screenshot, served as WebP in several widths (tools/landing/make-landing-images.mjs). */
interface Screenshot {
  /** File name stem under /landing/: `<stem>-<theme>-<width>.webp`. */
  readonly stem: string;
  readonly width: number;
  readonly height: number;
  /** Widths generated for `srcset`, largest first; the largest is the intrinsic size. */
  readonly widths: readonly number[];
  readonly alt: string;
  /** Rendered width in CSS pixels at the widest layout (for `sizes`). */
  readonly maxDisplayWidth: number;
}

interface ProductBlock {
  readonly id: string;
  readonly title: string;
  readonly text: string;
  readonly shot: Screenshot;
}

/** The product video (task 2.14): recorded by the Media workflow, copied here by tools/landing/make-landing-images.mjs. */
interface ProductVideo {
  readonly src: string;
  readonly poster: string;
  readonly captions: string;
  readonly width: number;
  readonly height: number;
  readonly label: string;
}

/** A coming release (docs/05-delivery/roadmap.md, release-scope.md), one line, no dates. */
interface NextRelease {
  readonly version: string;
  readonly title: string;
  readonly text: string;
}

interface EngineeringPoint {
  readonly title: string;
  readonly text: string;
  readonly links: readonly { readonly label: string; readonly href: string }[];
}

const repo = (path: string) => `${SOURCE_REPOSITORY_URL}/blob/main/${path}`;

/**
 * The public landing page (task 2.13, Q14): one statically prerendered page at the site root, in English. Two readers:
 * engineers and hiring managers at software consultancies, and independent hotel operators. No analytics, no
 * third-party requests, no cookies or storage; fonts and images are served from our own origin.
 *
 * The product name comes from {@link PRODUCT_NAME} only; prerendering writes it into the title, the meta description
 * and the Open Graph tags, so link previews show it without running JavaScript.
 */
@Component({
  selector: 'hos-root',
  imports: [NgTemplateOutlet],
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly config = inject(LANDING_CONFIG);

  protected readonly productName = PRODUCT_NAME;
  protected readonly demoUrl = this.config.demoUrl;
  protected readonly staffSignInUrl = this.config.staffSignInUrl;
  protected readonly linkedInUrl = this.config.linkedInUrl;
  protected readonly sourceUrl = SOURCE_REPOSITORY_URL;
  protected readonly licenseUrl = repo('LICENSE.md');
  protected readonly authorUrl = 'https://github.com/meryemcilingir';
  protected readonly year = 2026;
  protected readonly roadmapUrl = repo('docs/05-delivery/roadmap.md');

  protected readonly video: ProductVideo = {
    src: '/video/product-video.mp4',
    poster: '/video/product-video-poster.webp',
    captions: '/video/product-video.en.vtt',
    width: 1280,
    height: 720,
    label: `A one-minute recording of the ${PRODUCT_NAME} live demo, with captions`,
  };

  protected readonly next: readonly NextRelease[] = [
    {
      version: 'v0.3',
      title: 'Secure AI concierge',
      text:
        'a chat in the guest app that can only act through confirmed, permission-checked steps, and guest recovery ' +
        'that notices overdue and repeated complaints and opens a case for the manager.',
    },
    {
      version: 'v0.4',
      title: 'Automation',
      text: 'rules such as “repeat request → high priority and notify” with a dry run against the last 30 days.',
    },
    {
      version: 'v1.0',
      title: 'Ready for many hotels',
      text:
        'self-service sign-up, custom roles, data export and erasure tools, adapters for invoicing and channel ' +
        'managers, and a load-tested, security-reviewed release.',
    },
  ];

  protected readonly hero: Screenshot = {
    stem: 'command-center',
    width: 1440,
    height: 900,
    widths: [1440, 960, 640],
    alt: `The ${PRODUCT_NAME} Command Center: a rack of 42 rooms grouped by floor, each showing occupancy, cleanliness and service state, next to a list of rooms that need attention and the day's key figures.`,
    maxDisplayWidth: 1120,
  };

  protected readonly product: readonly ProductBlock[] = [
    {
      id: 'guest-experience',
      title: 'A living hotel, live',
      text:
        'Guests order dinner, ask for towels and switch on Do not disturb from their phone, in their own language. ' +
        'The kitchen display, the runner and housekeeping see it at once, and every delivered order lands on the bill. ' +
        'In the demo, the Hotel Day Simulator plays such an evening through the real application at sixty times speed.',
      shot: {
        stem: 'demo-room-service',
        width: 1440,
        height: 900,
        widths: [1440, 960, 640],
        alt: 'The live demo during a simulated room-service evening: the kitchen display with a new order, the runner on the way to room 107 with its order, and the F&B report, side by side.',
        maxDisplayWidth: 680,
      },
    },
    {
      id: 'front-desk',
      title: 'Front desk',
      text:
        "Today's arrivals, departures and in-house guests, room assignment, the guest folio and check-out in one " +
        'place. Two receptionists booking the last room at the same moment cannot both get it.',
      shot: {
        stem: 'front-desk',
        width: 1440,
        height: 900,
        widths: [1440, 960, 640],
        alt: "The front desk page: today's arrivals and departures with their rooms and status, the guests in house and rooms ready for check-in.",
        maxDisplayWidth: 680,
      },
    },
    {
      id: 'housekeeping',
      title: 'Housekeeping on the phone',
      text:
        'Housekeepers see their rooms in priority order on their phone and start, finish and hand over for inspection ' +
        'there. When a guest checks out, the room is on the list the moment the front desk confirms it.',
      shot: {
        stem: 'my-tasks',
        width: 720,
        height: 1560,
        widths: [720, 360],
        alt: "A housekeeper's task list on a phone: rooms in priority order, each with its task type and status and a button to start.",
        maxDisplayWidth: 300,
      },
    },
    {
      id: 'night-audit',
      title: 'Night audit',
      text:
        'Closes the business day in five steps: no-shows, room charges, the day’s figures and the new business ' +
        'date. A step that fails resumes where it stopped and never posts a charge twice.',
      shot: {
        stem: 'night-audit',
        width: 1440,
        height: 540,
        widths: [1440, 960, 640],
        alt: 'The night audit page after a completed run: five steps, each marked completed, and the new business date.',
        maxDisplayWidth: 680,
      },
    },
  ];

  protected readonly engineering: readonly EngineeringPoint[] = [
    {
      title: 'A modular monolith',
      text:
        'Ten modules in one deployable, each with its own PostgreSQL schema. They meet only through public contracts ' +
        'and events, and architecture tests fail the build when one reaches into another.',
      links: [{ label: 'ADR-0001: modular monolith', href: repo('docs/adr/0001-modular-monolith.md') }],
    },
    {
      title: 'Tenant isolation in the database',
      text:
        'Every tenant table has PostgreSQL row-level security under a role that cannot bypass it, and a test suite ' +
        'calls every endpoint as another hotel group and expects nothing back.',
      links: [
        { label: 'ADR-0002: row-level security', href: repo('docs/adr/0002-shared-schema-multitenancy-with-rls.md') },
        { label: 'Tenant isolation test report', href: repo('frontend/apps/staff/public/tenant-isolation.json') },
      ],
    },
    {
      title: 'Never double-sell a room',
      text:
        'Overlapping stays in the same room are refused by a PostgreSQL exclusion constraint, so the rule holds even ' +
        'when two people press the button at the same moment.',
      links: [
        { label: 'Room assignment in the data design', href: repo('docs/01-architecture/data-and-persistence.md') },
      ],
    },
    {
      title: 'Outbox and inbox',
      text:
        'A state change and the event it raises are saved in one transaction, and every consumer records what it has ' +
        'handled, so a retried event is never applied twice.',
      links: [{ label: 'ADR-0003: outbox and inbox', href: repo('docs/adr/0003-minimal-outbox-inbox.md') }],
    },
    {
      title: 'Real time with SignalR',
      text:
        'A change at the front desk reaches the room board and the housekeeper’s phone within a second, and a screen ' +
        'that lost its connection catches up on what it missed.',
      links: [{ label: 'Real-time design and resync', href: repo('docs/01-architecture/realtime.md') }],
    },
    {
      title: 'Giving an LLM authority without trusting it',
      text:
        'The AI concierge may only propose: every order or request is a card with the server’s prices and the ' +
        'guest’s own room, carried out only by a tap. Answers come from the hotel’s own facts, personal data is ' +
        'replaced before any call, and 34 injection attempts must fail on every push.',
      links: [
        {
          label: 'ADR-0033: the grounded, confirmed concierge',
          href: repo('docs/adr/0033-ai-concierge-grounded-confirmed-limited.md'),
        },
        { label: 'The article (draft)', href: repo('docs/articles/giving-an-llm-authority-without-trusting-it.md') },
      ],
    },
    {
      title: 'Shuffled end-to-end tests, zero retries',
      text:
        'Playwright runs the whole suite in random orders with no retries: a test that passes only in one order, or ' +
        'only on the second try, fails the build.',
      links: [
        {
          label: 'The shuffled E2E workflow',
          href: `${SOURCE_REPOSITORY_URL}/blob/main/.github/workflows/e2e-shuffled.yml`,
        },
      ],
    },
  ];

  constructor() {
    const title = productTitle('Live operations for independent hotels');
    const description =
      `${PRODUCT_NAME} is a live operations board for independent hotels. Front desk, housekeeping, maintenance and ` +
      'management see the same picture in real time.';
    const url = `${PRODUCT_SITE_URL}/`;
    const image = `${PRODUCT_SITE_URL}/og-image.png`;

    inject(Title).setTitle(title);
    const meta = inject(Meta);
    const tags: MetaDefinition[] = [
      { name: 'description', content: description },
      { name: 'application-name', content: PRODUCT_NAME },
      { property: 'og:type', content: 'website' },
      { property: 'og:site_name', content: PRODUCT_NAME },
      { property: 'og:title', content: title },
      { property: 'og:description', content: description },
      { property: 'og:url', content: url },
      { property: 'og:image', content: image },
      { property: 'og:image:width', content: '1200' },
      { property: 'og:image:height', content: '630' },
      {
        property: 'og:image:alt',
        content: `The ${PRODUCT_NAME} Command Center with every room of a hotel on one rack.`,
      },
      { name: 'twitter:card', content: 'summary_large_image' },
      { name: 'twitter:title', content: title },
      { name: 'twitter:description', content: description },
      { name: 'twitter:image', content: image },
    ];
    for (const tag of tags) {
      meta.updateTag(tag);
    }

    const document = inject(DOCUMENT);
    let canonical = document.head.querySelector<HTMLLinkElement>('link[rel="canonical"]');
    if (!canonical) {
      canonical = document.createElement('link');
      canonical.setAttribute('rel', 'canonical');
      document.head.appendChild(canonical);
    }
    canonical.setAttribute('href', url);
  }

  /** `srcset` of one theme's files. */
  protected srcset(shot: Screenshot, theme: 'light' | 'dark'): string {
    return shot.widths.map((width) => `${this.src(shot, theme, width)} ${width}w`).join(', ');
  }

  protected src(shot: Screenshot, theme: 'light' | 'dark', width = shot.widths[0]): string {
    return `/landing/${shot.stem}-${theme}-${width}.webp`;
  }

  /** The screen's width less the page margins, at most the width the layout gives the image. */
  protected sizes(shot: Screenshot): string {
    return `min(${shot.maxDisplayWidth}px, calc(100vw - 32px))`;
  }
}
