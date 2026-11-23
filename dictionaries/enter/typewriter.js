(t, p, ctx) => {
  const chars = Array.from(ctx.text);
  const visible = chars.slice(0, Math.round(t * chars.length)).join('');
  const cursor = { none: '', bar: '|', block: '█', underscore: '_' }[p.cursorStyle];
  return { text: t < 1 ? visible + cursor : ctx.text };
}
