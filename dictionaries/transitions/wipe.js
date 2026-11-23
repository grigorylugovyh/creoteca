(t, p) => {
  const hidden = `${(1 - t) * 100}%`;
  const inset = { right: `0 ${hidden} 0 0`, left: `0 0 0 ${hidden}`, down: `0 0 ${hidden} 0`, up: `${hidden} 0 0 0` }[p.direction];
  return { out: {}, in: { clip: t >= 1 ? null : `inset(${inset})` } };
}
