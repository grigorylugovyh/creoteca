(t, p) => {
  const keys = [0, p.angle, -p.angle, p.angle, -p.angle, 0];
  const k = Math.min(4, Math.floor(t * 5));
  const u = t * 5 - k;
  return { rotate: keys[k] + (keys[k + 1] - keys[k]) * (1 - Math.cos(Math.PI * u)) / 2 };
}
