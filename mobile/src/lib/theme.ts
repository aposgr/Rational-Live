import { useColorScheme } from 'react-native';

const light = {
  background: '#F3F5F8', card: '#FFFFFF', text: '#14202E', muted: '#5A6878',
  border: '#D5DCE4', accent: '#0B5CAD', onAccent: '#FFFFFF', error: '#B3261E',
};
const dark: typeof light = {
  background: '#0F151C', card: '#1A222C', text: '#EEF2F6', muted: '#9AA8B7',
  border: '#2D3947', accent: '#7DB8F5', onAccent: '#0B1B2B', error: '#FF9C94',
};

export const useTheme = () => (useColorScheme() === 'dark' ? dark : light);

export function formatDate(utc: string): string {
  const date = new Date(utc);
  const today = date.toDateString() === new Date().toDateString();
  return today
    ? date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleString([], { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}
