export const euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

export function formatPrice(price: number): string {
  return price === 0 ? 'Gratuita' : euros.format(price);
}

export function experiencePrice(price: number): string {
  return price === 0 ? 'Gratuita' : euros.format(price) + ' a persona';
}

export function timestampFormatter(timeStyle: 'short' | 'medium') {
  const format = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short', timeStyle });
  return (value: string) => format.format(Date.parse(value));
}
