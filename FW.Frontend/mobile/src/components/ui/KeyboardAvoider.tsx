import { useContext, type ReactNode } from 'react';
import { KeyboardAvoidingView, StyleSheet } from 'react-native';
import { HeaderHeightContext } from 'expo-router/react-navigation';

/** Đẩy nội dung lên trên bàn phím. Android edge-to-edge không tự thu nhỏ cửa sổ nên cần cả hai nền tảng. */
export function KeyboardAvoider({ children }: { children: ReactNode }) {
  // Màn hình có thanh tiêu đề phải bù đúng chiều cao của nó; không có thì là 0
  const headerHeight = useContext(HeaderHeightContext) ?? 0;
  return (
    <KeyboardAvoidingView style={styles.flex} behavior="padding" keyboardVerticalOffset={headerHeight}>
      {children}
    </KeyboardAvoidingView>
  );
}

const styles = StyleSheet.create({ flex: { flex: 1 } });
