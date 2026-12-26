/** The staff roles of the demo's role bar (ADR-0007; v0.2 roles since task 3.12), as the role switch expects them. */
export const DEMO_ROLES = [
  'Receptionist',
  'FrontOfficeManager',
  'Housekeeper',
  'HousekeepingSupervisor',
  'Technician',
  'Kitchen',
  'Runner',
  'FoodAndBeverageManager',
  'Manager',
] as const;
export type DemoRole = (typeof DEMO_ROLES)[number];

/** Which of the sandbox's hotels: the template hotel or its sibling, Harbor City Hotel (isolation playground). */
export type DemoHotelSide = 'Hotel' | 'Sibling';

export interface DemoHotel {
  readonly tenantId: string;
  readonly name: string;
  readonly accentLight: string | null;
  readonly accentDark: string | null;
}

/** The visitor's sandbox as `POST /api/demo/sandboxes` answered it; the token opens it (kept in this browser only). */
export interface DemoSandbox {
  readonly id: string;
  readonly token: string;
  readonly expiresAt: string;
  readonly hotel: DemoHotel;
  readonly sibling: DemoHotel;
}

/** A demo panel: the staff app inside the demo shell's iframe, signed in as one role. */
export interface DemoPanel {
  readonly role: DemoRole;
  readonly hotel: DemoHotelSide;
}

export const DEMO_SANDBOX_STORAGE_KEY = 'hos.demo.sandbox';
const PANEL_PREFIX = 'hos-demo-panel:';

/** Query parameter of a panel's first URL (`?demoPanel=Housekeeper:Hotel`). */
export const DEMO_PANEL_PARAMETER = 'demoPanel';

/**
 * The window name of a panel. A frame keeps its name across navigations and reloads inside it, so a panel stays the
 * same role wherever the visitor goes in it. The demo shell opens a panel with {@link DEMO_PANEL_PARAMETER}; the app
 * moves it into the window name on its first load ({@link resolveDemoPanel}).
 */
export function demoPanelName(panel: DemoPanel): string {
  return `${PANEL_PREFIX}${panel.role}:${panel.hotel}`;
}

/** The panel this window is, from its name; `null` for a normal window. */
export function readDemoPanel(windowName: string | undefined): DemoPanel | null {
  if (!windowName?.startsWith(PANEL_PREFIX)) {
    return null;
  }

  const [role, hotel] = windowName.slice(PANEL_PREFIX.length).split(':');
  return (DEMO_ROLES as readonly string[]).includes(role ?? '') && (hotel === 'Hotel' || hotel === 'Sibling')
    ? { role: role as DemoRole, hotel }
    : null;
}

/**
 * The panel this window is: from its name, or — on a panel's first load — from the URL, which is then kept in the
 * window name for every later navigation. Only inside a frame: a top-level window is never a panel.
 */
export function resolveDemoPanel(window: Window | null | undefined): DemoPanel | null {
  if (!window || window.top === window) {
    return null;
  }

  const named = readDemoPanel(window.name);
  if (named) {
    return named;
  }

  const fromUrl = new URLSearchParams(window.location.search).get(DEMO_PANEL_PARAMETER);
  const panel = readDemoPanel(fromUrl ? `${PANEL_PREFIX}${fromUrl}` : undefined);
  if (panel) {
    window.name = demoPanelName(panel);
  }
  return panel;
}

export function readDemoSandbox(storage: Storage | undefined): DemoSandbox | null {
  try {
    const raw = storage?.getItem(DEMO_SANDBOX_STORAGE_KEY);
    const sandbox = raw ? (JSON.parse(raw) as DemoSandbox) : null;
    return sandbox && Date.parse(sandbox.expiresAt) > Date.now() ? sandbox : null;
  } catch {
    return null;
  }
}

export function writeDemoSandbox(storage: Storage | undefined, sandbox: DemoSandbox | null): void {
  try {
    if (sandbox) {
      storage?.setItem(DEMO_SANDBOX_STORAGE_KEY, JSON.stringify(sandbox));
    } else {
      storage?.removeItem(DEMO_SANDBOX_STORAGE_KEY);
    }
  } catch {
    // Storage unavailable (private mode): the demo still runs in this window.
  }
}
