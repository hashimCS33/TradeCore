import * as React from 'react';
import { DashboardPilotPage } from '@/pages/DashboardPilotPage';

// Separate chunk: the app and the current landing page never download the story code or GSAP.
const StoryPage = React.lazy(() => import('@/pages/StoryPage'));

export function App() {
  if (window.location.pathname === '/story') {
    return (
      <React.Suspense fallback={<div style={{ minHeight: '100vh', background: '#0A1128' }} />}>
        <StoryPage />
      </React.Suspense>
    );
  }
  return <DashboardPilotPage />;
}

export default App;
