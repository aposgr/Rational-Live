import * as Notifications from 'expo-notifications';
import { router, Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect } from 'react';
import { ActivityIndicator, Platform, View } from 'react-native';

import { SessionProvider, useSession } from '@/lib/session';
import { useTheme } from '@/lib/theme';

export default function RootLayout() {
  return (
    <SessionProvider>
      <Screens />
      <StatusBar style="auto" />
    </SessionProvider>
  );
}

function Screens() {
  const { user } = useSession();
  const theme = useTheme();

  if (user === undefined) {
    return (
      <View style={{ flex: 1, justifyContent: 'center', backgroundColor: theme.background }}>
        <ActivityIndicator color={theme.accent} />
      </View>
    );
  }
  return (
    <>
      <Stack
        screenOptions={{
          headerStyle: { backgroundColor: theme.card },
          headerTintColor: theme.accent,
          headerTitleStyle: { color: theme.text },
          contentStyle: { backgroundColor: theme.background },
        }}>
        <Stack.Protected guard={user !== null}>
          <Stack.Screen name="index" options={{ title: 'Rational Live' }} />
          <Stack.Screen name="message/[id]" options={{ title: 'Message' }} />
        </Stack.Protected>
        <Stack.Protected guard={user === null}>
          <Stack.Screen name="login" options={{ headerShown: false }} />
        </Stack.Protected>
      </Stack>
      {user !== null && Platform.OS !== 'web' && <OpenTappedNotification />}
    </>
  );
}

/** Opens the message when the customer taps its notification, also when that starts the app. */
function OpenTappedNotification() {
  const response = Notifications.useLastNotificationResponse();
  useEffect(() => {
    const id = response?.notification.request.content.data?.messageId;
    if (typeof id !== 'number') return;
    Notifications.clearLastNotificationResponse();
    router.push({ pathname: '/message/[id]', params: { id: String(id) } });
  }, [response]);
  return null;
}
