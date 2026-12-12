// Optional generated media. Missing files simply fall back to the drawn scene.
const files = import.meta.glob('../../assets/story/*.{avif,webp,jpg,jpeg,png,mp4}', {
  eager: true,
  query: '?url',
  import: 'default',
}) as Record<string, string>;

function find(name: string, video = false): string | undefined {
  const match = Object.keys(files).find(
    (path) => path.split('/').pop()!.replace(/\.[^.]+$/, '') === name && path.endsWith('.mp4') === video,
  );
  return match && files[match];
}

export const storyMedia = {
  heroWide: find('hero-dawn-wide'),
  heroTall: find('hero-dawn-tall'),
  heroVideo: find('hero-dawn', true),
  carton: find('carton'),
};
