// Prices in cents. The checkout, the terminal and the report use the same rule.
export function order(subtotal, threshold) {
  const delivery = subtotal >= threshold ? 0 : 400;
  return { delivery, total: subtotal + delivery };
}

export const money = cents => `$${(cents / 100).toFixed(2)}`;

export function testReport(threshold) {
  const cases = [
    ['Charge $4 below the threshold', threshold - 1, 400],
    [`Free delivery at ${money(threshold)}`, threshold, 0],
    ['Free delivery above the threshold', threshold + 1, 0],
  ];
  const xml = cases.map(([name, value, fee]) => {
    const { delivery, total } = order(value, threshold);
    if (delivery !== fee || total !== value + fee) throw new Error(name);
    return `  <testcase classname="Delivery" name="${name}" />`;
  });
  return `<testsuite name="Checkout" tests="3" failures="0">\n${xml.join('\n')}\n</testsuite>\n`;
}
