import * as Notifications from 'expo-notifications';
import { router, Stack, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AppState, FlatList, Linking, Platform, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';

import { api, type Message } from '@/lib/api';
import { startPushes, type PushState } from '@/lib/push';
import { useSession } from '@/lib/session';
import { formatDate, useTheme } from '@/lib/theme';

const PAGE_SIZE = 50;

export default function Messages() {
  const { user, signOut, authorized } = useSession();
  const theme = useTheme();
  const [messages, setMessages] = useState<Message[] | null>(null);
  const [error, setError] = useState('');
  const [refreshing, setRefreshing] = useState(false);
  const [hasOlder, setHasOlder] = useState(false);
  const [push, setPush] = useState<PushState | null>(null);
  const loadingOlder = useRef(false);

  const load = useCallback(async () => {
    try {
      const latest = await authorized((token) => api.messages(token));
      setMessages(latest);
      setHasOlder(latest.length === PAGE_SIZE);
      setError('');
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [authorized]);

  const registerPushes = useCallback(async (askPermission: boolean) => {
    try {
      setPush(await startPushes(askPermission, (pushToken) => authorized((token) => api.registerDevice(token, pushToken))));
    } catch (e) {
      // Usually offline; tried again the next time the app is opened.
      console.warn('Could not register for pushes', e);
    }
  }, [authorized]);

  // On entering the screen, also when coming back from a message.
  useFocusEffect(useCallback(() => void load(), [load]));

  useEffect(() => {
    void registerPushes(true);
    const appState = AppState.addEventListener('change', (state) => {
      if (state !== 'active') return;
      void load();
      void registerPushes(false);
    });
    const received = Platform.OS === 'web' ? null : Notifications.addNotificationReceivedListener(() => void load());
    return () => {
      appState.remove();
      received?.remove();
    };
  }, [load, registerPushes]);

  async function refresh() {
    setRefreshing(true);
    await load();
    setRefreshing(false);
  }

  async function loadOlder() {
    if (!hasOlder || loadingOlder.current || !messages?.length) return;
    loadingOlder.current = true;
    try {
      const older = await authorized((token) => api.messages(token, messages[messages.length - 1].id));
      setMessages((current) => {
        const known = new Set(current?.map((m) => m.id));
        return [...(current ?? []), ...older.filter((m) => !known.has(m.id))];
      });
      setHasOlder(older.length === PAGE_SIZE);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      loadingOlder.current = false;
    }
  }

  return (
    <>
      <Stack.Screen
        options={{
          headerRight: () => (
            <Pressable onPress={signOut} accessibilityRole="button" hitSlop={10} style={styles.logout}>
              <Text style={{ color: theme.accent, fontSize: 16 }}>Log out</Text>
            </Pressable>
          ),
        }}
      />
      <FlatList
        data={messages ?? []}
        keyExtractor={(m) => String(m.id)}
        contentContainerStyle={styles.list}
        refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} tintColor={theme.accent} />}
        onEndReached={loadOlder}
        ListHeaderComponent={
          <>
            <Text style={[styles.greeting, { color: theme.muted }]}>{user?.displayName}</Text>
            {push === 'denied' && (
              <Pressable
                style={[styles.card, { backgroundColor: theme.card, borderColor: theme.accent }]}
                onPress={() => Linking.openSettings()}
                accessibilityRole="button">
                <Text style={{ color: theme.text, fontSize: 15 }}>
                  Notifications are turned off for this app. Tap to open the settings and allow them.
                </Text>
              </Pressable>
            )}
            {error !== '' && <Text style={[styles.error, { color: theme.error }]}>{error}</Text>}
          </>
        }
        ListEmptyComponent={
          error === '' ? (
            <Text style={[styles.empty, { color: theme.muted }]}>{messages ? 'No messages yet.' : 'Loading…'}</Text>
          ) : undefined
        }
        renderItem={({ item }) => (
          <Pressable
            style={[styles.card, { backgroundColor: theme.card, borderColor: theme.border }]}
            onPress={() => router.push({ pathname: '/message/[id]', params: { id: String(item.id) } })}
            accessibilityRole="button"
            accessibilityLabel={`${item.read ? '' : 'Unread. '}${item.title}. ${item.body}`}>
            <View style={styles.row}>
              {!item.read && <View style={[styles.dot, { backgroundColor: theme.accent }]} />}
              <Text style={[styles.title, { color: theme.text, fontWeight: item.read ? '500' : '700' }]} numberOfLines={1}>
                {item.title}
              </Text>
              <Text style={{ color: theme.muted, fontSize: 13 }}>{formatDate(item.sentUtc)}</Text>
            </View>
            <Text style={{ color: theme.muted, fontSize: 15 }} numberOfLines={2}>
              {item.body}
            </Text>
          </Pressable>
        )}
      />
    </>
  );
}

const styles = StyleSheet.create({
  list: { padding: 16, width: '100%', maxWidth: 700, alignSelf: 'center' },
  logout: { paddingHorizontal: 12 },
  greeting: { fontSize: 15, marginBottom: 12 },
  card: { borderWidth: 1, borderRadius: 12, padding: 14, marginBottom: 10, gap: 6 },
  row: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  dot: { width: 9, height: 9, borderRadius: 5 },
  title: { flex: 1, fontSize: 17 },
  error: { fontSize: 15, marginBottom: 12 },
  empty: { fontSize: 16, textAlign: 'center', marginTop: 48 },
});
