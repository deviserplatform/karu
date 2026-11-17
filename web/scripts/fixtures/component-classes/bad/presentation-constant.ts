const LINK_CLASS = 'rounded-full border px-3 py-1 text-sm whitespace-nowrap';
const OTHER = 'border-line bg-surface hover:bg-primary-50';
const BADGE: Record<string, string> = { Pending: 'bg-primary-50 text-primary-700' };
export const badgeClass = (s: string) => 'inline-block rounded-full ' + (BADGE[s] ?? 'bg-canvas text-muted');
export { LINK_CLASS, OTHER };
