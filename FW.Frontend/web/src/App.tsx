import { useSessionGuard } from '@/hooks/useSessionGuard';
import { AppRouter } from '@/routes/AppRouter';

export default function App() {
  useSessionGuard();
  return <AppRouter />;
}
