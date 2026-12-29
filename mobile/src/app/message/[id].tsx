import { useLocalSearchParams } from 'expo-router';
import { useEffect, useState } from 'react';
import { ActivityIndicator, ScrollView, StyleSheet, Text } from 'react-native';

import { api, ApiError, type Message } from '@/lib/api';
import { useSession } from '@/lib/session';
import { formatDate, useTheme } from '@/lib/theme';

export default function MessageScreen() {
  const id = Number(useLocalSearchParams<{ id: string }>().id);
  const { authorized } = useSession();
  const theme = useTheme();
  const [message, setMessage] = useState<Message | null>(null);
  const [error, setError] = useState('');

  useEffect(() => {
    let current = true;
    setMessage(null);
    setError('');
    authorized((token) => api.message(token, id))
      .then((loaded) => {
        if (!current) return;
        setMessage(loaded);
        if (!loaded.read) authorized((token) => api.markRead(token, id)).catch(() => {});
      })
      .catch((e) => {
        if (!current) return;
        setError(e instanceof ApiError && e.status === 404 ? 'This message is not available.' : e.message);
      });
    return () => {
      current = false;
    };
  }, [authorized, id]);

  return (
    <ScrollView contentContainerStyle={styles.container}>
      {error !== '' && <Text style={{ color: theme.error, fontSize: 16 }}>{error}</Text>}
      {!message && error === '' && <ActivityIndicator color={theme.accent} />}
      {message && (
        <>
          <Text style={[styles.title, { color: theme.text }]} selectable>
            {message.title}
          </Text>
          <Text style={{ color: theme.muted, fontSize: 14 }}>{formatDate(message.sentUtc)}</Text>
          <Text style={[styles.body, { color: theme.text }]} selectable>
            {message.body}
          </Text>
        </>
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: { padding: 20, gap: 8, width: '100%', maxWidth: 700, alignSelf: 'center' },
  title: { fontSize: 24, fontWeight: '700' },
  body: { fontSize: 17, lineHeight: 25, marginTop: 12 },
});
