function escapeHtml(text: string): string {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

/**
 * Safely converts common Steam Workshop BBCode tags into clean HTML for the Archive Inspector.
 */
export function renderBbcode(raw: string): string {
  if (!raw.trim()) return '';

  let html = escapeHtml(raw.replace(/\r\n/g, '\n'));
  html = html.replace(/\[hr\]\[\/hr\]|\[hr\]/gi, '<hr class="bb-hr">');
  html = html.replace(/\[h1\]([\s\S]*?)\[\/h1\]/gi, '<h4 class="bb-h1">$1</h4>');
  html = html.replace(/\[h2\]([\s\S]*?)\[\/h2\]/gi, '<h5 class="bb-h2">$1</h5>');
  html = html.replace(/\[h3\]([\s\S]*?)\[\/h3\]/gi, '<h6 class="bb-h3">$1</h6>');
  html = html.replace(/\[b\]([\s\S]*?)\[\/b\]/gi, '<strong>$1</strong>');
  html = html.replace(/\[i\]([\s\S]*?)\[\/i\]/gi, '<em>$1</em>');
  html = html.replace(/\[u\]([\s\S]*?)\[\/u\]/gi, '<u>$1</u>');
  html = html.replace(/\[strike\]([\s\S]*?)\[\/strike\]/gi, '<s>$1</s>');
  html = html.replace(/\[code\]([\s\S]*?)\[\/code\]/gi, '<code class="bb-code">$1</code>');
  html = html.replace(/\[url=([^\]]+)\]([\s\S]*?)\[\/url\]/gi, '<span class="bb-link" title="$1">$2</span>');
  html = html.replace(/\[\*\]\s*/gi, '<span class="bb-bullet">• </span>');
  html = html.replace(/\[\/?(?:list|olist|quote|spoiler|table|tr|th|td|noparse)\]/gi, '');
  html = html.replace(/\n{3,}/g, '\n\n').replace(/\n/g, '<br>');
  html = html.replace(/(<\/h[4-6]>|<hr class="bb-hr">)<br>/g, '$1');
  return html;
}
