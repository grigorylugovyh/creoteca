(t, p, ctx) => {
  if (t >= 1) return { text: ctx.text };
  let index = 0;
  const text = ctx.text.replace(/\d+(?:[   ]\d{3})*(?:[.,]\d+)?/g, token => {
    if (p.mode === 'firstNumber' && index++ > 0) return token;
    const space = (token.match(/[   ]/) || [''])[0];
    const point = (token.match(/[.,]/) || [''])[0];
    const decimals = point ? token.split(point)[1].length : 0;
    const target = parseFloat(token.replace(/[   ]/g, '').replace(',', '.'));
    const [whole, fraction] = (p.startValue + (target - p.startValue) * t).toFixed(decimals).split('.');
    const grouped = space ? whole.replace(/\B(?=(\d{3})+(?!\d))/g, space) : whole;
    return fraction ? grouped + point + fraction : grouped;
  });
  return { text };
}
