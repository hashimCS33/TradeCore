import { storyMedia } from './media';

/** Scene 0: a shutter rises on the warehouse at dawn. */
export function DawnScene({ playVideo }: { playVideo: boolean }) {
  const { heroWide, heroTall, heroVideo } = storyMedia;
  const poster = heroWide ?? heroTall;

  return (
    <section className="story-dawn" aria-labelledby="storyTitle">
      <div className="story-view" aria-hidden="true">
        {playVideo && heroVideo ? (
          <video className="story-media" src={heroVideo} poster={poster} preload="auto" muted playsInline />
        ) : poster ? (
          <picture>
            {heroTall && <source media="(max-width: 899px)" srcSet={heroTall} />}
            <img className="story-media" src={poster} alt="" fetchPriority="high" />
          </picture>
        ) : (
          <div className="story-drawn">
            {[5, 7, 4, 6, 3].map((height, column) => (
              <div key={column} className="story-column">
                {Array.from({ length: height }, (_, i) => (
                  <span key={i} className="story-box" />
                ))}
              </div>
            ))}
          </div>
        )}
      </div>
      <div className="story-shutter" aria-hidden="true" />
      <div className="story-scrim" aria-hidden="true" />
      <div className="story-dawn-copy">
        <h1 id="storyTitle">يوم التاجر يبدأ من المخزن</h1>
        <p>كرتونة واحدة، نتابعها من لحظة وصولها حتى يُحصَّل ثمنها.</p>
        <p className="story-hint">مرّر لتفتح المخزن</p>
      </div>
    </section>
  );
}
