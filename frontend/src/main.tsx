import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from '@/App';
import '@/index.css';
import '@/app.css';

// Applying the preloaded font sheet from script keeps it from blocking the first paint.
const fonts = document.getElementById('app-fonts') as HTMLLinkElement | null;
if (fonts) fonts.rel = 'stylesheet';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
