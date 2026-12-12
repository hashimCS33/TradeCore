import { HeroDashboard } from './HeroDashboard';
import './home.css';

export default function SignInShowcase() {
  return (
    <div className="home-stage" style={{ pointerEvents: 'none' }}>
      <div className="home-glow" />
      <div style={{ transform: 'perspective(1800px) rotateY(11deg) rotateX(3deg) skewX(3deg)' }}>
        <HeroDashboard />
      </div>
    </div>
  );
}
