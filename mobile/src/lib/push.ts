import Constants from 'expo-constants';
import * as Device from 'expo-device';
import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';

export type PushState = 'on' | 'denied' | 'unavailable';

if (Platform.OS !== 'web') {
  // Also show notifications that arrive while the app is open.
  Notifications.setNotificationHandler({
    handleNotification: async () => ({
      shouldShowBanner: true,
      shouldShowList: true,
      shouldPlaySound: true,
      shouldSetBadge: false,
    }),
  });
}

/** Asks for permission if allowed to, and hands this phone's push token to `register`. */
export async function startPushes(
  askPermission: boolean,
  register: (pushToken: string) => Promise<void>
): Promise<PushState> {
  const projectId: string | undefined = Constants.expoConfig?.extra?.eas?.projectId ?? Constants.easConfig?.projectId;
  if (Platform.OS === 'web' || !Device.isDevice || !projectId) return 'unavailable';

  if (Platform.OS === 'android') {
    // Android 13 only shows the permission question once a channel exists.
    await Notifications.setNotificationChannelAsync('default', {
      name: 'Notifications',
      importance: Notifications.AndroidImportance.HIGH,
    });
  }
  let permission = await Notifications.getPermissionsAsync();
  if (askPermission && !permission.granted && permission.canAskAgain) {
    permission = await Notifications.requestPermissionsAsync();
  }
  if (!permission.granted) return 'denied';

  const { data } = await Notifications.getExpoPushTokenAsync({ projectId });
  await register(data);
  return 'on';
}

export async function stopPushes(): Promise<void> {
  if (Platform.OS === 'web') return;
  try {
    await Notifications.unregisterForNotificationsAsync();
  } catch (e) {
    console.warn('Could not turn off pushes', e);
  }
}
