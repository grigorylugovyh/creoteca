(t, p) => {
  if (t >= 1) return p.target === 'text' ? { style: { color: p.to } } : { style: { 'background-color': p.to } };
  const sweep = `${t * 50}%`;
  const image = `linear-gradient(90deg, ${p.to} 0%, ${p.to} ${sweep}, ${p.from} ${sweep}, ${p.from} calc(100% - ${sweep}), ${p.to} calc(100% - ${sweep}), ${p.to} 100%)`;
  return p.target === 'text'
    ? { style: { 'background-image': image, color: 'transparent', '-webkit-background-clip': 'text', 'background-clip': 'text' } }
    : { style: { 'background-image': image } };
}
