import { takeFragmentValue } from './fragment';

describe('URL fragment secrets', () => {
  it('reads the value and removes the fragment from the address bar and history', () => {
    history.replaceState(null, '', '/enter#t=abc_DEF-123');

    expect(takeFragmentValue('t')).toBe('abc_DEF-123');
    expect(window.location.hash).toBe('');
    expect(window.location.pathname).toBe('/enter');
  });

  it('ignores oversized values', () => {
    history.replaceState(null, '', `/room#c=${'x'.repeat(65)}`);

    expect(takeFragmentValue('c')).toBeNull();
    expect(window.location.hash).toBe('');
  });
});
