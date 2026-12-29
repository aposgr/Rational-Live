import { useRef, useState, type ComponentRef } from 'react';
import {
  ActivityIndicator, KeyboardAvoidingView, Platform, Pressable, ScrollView, StyleSheet, Text, TextInput,
} from 'react-native';

import { hasFixedServer } from '@/lib/api';
import { useSession } from '@/lib/session';
import { useTheme } from '@/lib/theme';

export default function Login() {
  const { signIn, server: lastServer } = useSession();
  const theme = useTheme();
  const [server, setServer] = useState(lastServer);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const passwordInput = useRef<ComponentRef<typeof TextInput>>(null);

  const ready = username.trim() !== '' && password !== '' && (hasFixedServer || server.trim() !== '') && !busy;
  const input = [styles.input, { color: theme.text, backgroundColor: theme.card, borderColor: theme.border }];

  async function submit() {
    if (!ready) return;
    setBusy(true);
    setError('');
    try {
      await signIn(username, password, server);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setBusy(false);
    }
  }

  return (
    <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === 'ios' ? 'padding' : 'height'}>
      <ScrollView contentContainerStyle={styles.container} keyboardShouldPersistTaps="handled">
        <Text style={[styles.title, { color: theme.text }]}>Rational Live</Text>
        {!hasFixedServer && (
          <>
            <Text style={[styles.label, { color: theme.text }]}>Server address</Text>
            <TextInput
              style={input}
              value={server}
              onChangeText={setServer}
              accessibilityLabel="Server address"
              placeholder="192.168.1.10:5243"
              placeholderTextColor={theme.muted}
              autoCapitalize="none"
              autoCorrect={false}
              keyboardType="url"
            />
          </>
        )}
        <Text style={[styles.label, { color: theme.text }]}>Username</Text>
        <TextInput
          style={input}
          value={username}
          onChangeText={setUsername}
          accessibilityLabel="Username"
          autoCapitalize="none"
          autoCorrect={false}
          autoComplete="username"
          textContentType="username"
          returnKeyType="next"
          submitBehavior="submit"
          onSubmitEditing={() => passwordInput.current?.focus()}
        />
        <Text style={[styles.label, { color: theme.text }]}>Password</Text>
        <TextInput
          ref={passwordInput}
          style={input}
          value={password}
          onChangeText={setPassword}
          accessibilityLabel="Password"
          secureTextEntry
          autoCapitalize="none"
          autoComplete="current-password"
          textContentType="password"
          returnKeyType="go"
          onSubmitEditing={submit}
        />
        {error !== '' && (
          <Text style={[styles.error, { color: theme.error }]} accessibilityRole="alert">
            {error}
          </Text>
        )}
        <Pressable
          style={[styles.button, { backgroundColor: theme.accent, opacity: ready ? 1 : 0.5 }]}
          onPress={submit}
          disabled={!ready}
          accessibilityRole="button">
          {busy ? (
            <ActivityIndicator color={theme.onAccent} />
          ) : (
            <Text style={[styles.buttonText, { color: theme.onAccent }]}>Log in</Text>
          )}
        </Pressable>
      </ScrollView>
    </KeyboardAvoidingView>
  );
}

const styles = StyleSheet.create({
  container: { flexGrow: 1, justifyContent: 'center', padding: 24, width: '100%', maxWidth: 480, alignSelf: 'center' },
  title: { fontSize: 32, fontWeight: '700', marginBottom: 32 },
  label: { fontSize: 15, fontWeight: '600', marginBottom: 6 },
  input: { borderWidth: 1, borderRadius: 10, padding: 14, fontSize: 17, marginBottom: 18 },
  error: { fontSize: 15, marginBottom: 16 },
  button: { borderRadius: 10, minHeight: 52, alignItems: 'center', justifyContent: 'center' },
  buttonText: { fontSize: 17, fontWeight: '600' },
});
