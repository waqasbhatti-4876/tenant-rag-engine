import DOMPurify from 'dompurify';
import { Marked } from 'marked';
import type { SavedCitation } from '../../core/api/api-types';

// An answer is written by a model that has read the tenant's documents, so it is untrusted (06 §7):
// a prompt-injected document could make it write a script, a form, or an image whose address
// carries data away (images load without a click). Markdown becomes HTML, DOMPurify keeps only
// what an answer needs, and links open in a new tab, https only.

const markdown = new Marked({ gfm: true });

const ALLOWED_TAGS = [
  'p',
  'br',
  'hr',
  'strong',
  'em',
  'del',
  'code',
  'pre',
  'blockquote',
  'ul',
  'ol',
  'li',
  'h1',
  'h2',
  'h3',
  'h4',
  'table',
  'thead',
  'tbody',
  'tr',
  'th',
  'td',
  'a',
];

DOMPurify.addHook('afterSanitizeAttributes', (node) => {
  if (node.tagName === 'A') {
    node.setAttribute('target', '_blank');
    node.setAttribute('rel', 'noopener noreferrer');
  }
});

/** [1], or several sources at once: [1, 2] (the server's format, 04 §5). */
const MARKER = /\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\]/g;

/** "report.pdf, page 4", or "Source removed" when its document was deleted. */
export function sourceLabel(citation: SavedCitation): string {
  return citation.documentId === null
    ? 'Source removed'
    : `${citation.fileName}, page ${citation.page}`;
}

/**
 * The answer as safe HTML, with each [n] whose source is known as a citation chip: a button with
 * data-cite="n". A marker whose source has not arrived yet stays text, and becomes a chip with
 * the citation event.
 */
export function renderAnswer(text: string, citations: readonly SavedCitation[]): DocumentFragment {
  const html = markdown.parse(text, { async: false });
  const fragment =
    DOMPurify.sanitize(html, {
      ALLOWED_TAGS,
      ALLOWED_ATTR: ['href', 'align'],
      ALLOWED_URI_REGEXP: /^https:/i,
      RETURN_DOM_FRAGMENT: true,
    }) ?? document.createDocumentFragment(); // null only where there is no DOM at all
  addCitationChips(fragment, new Map(citations.map((c) => [c.n, c])));
  return fragment;
}

function addCitationChips(root: DocumentFragment, byNumber: Map<number, SavedCitation>): void {
  const document = root.ownerDocument;
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  const texts: Text[] = [];
  for (let node = walker.nextNode(); node !== null; node = walker.nextNode()) {
    // Code is shown as written: "[1]" in code is not a citation.
    if (node.parentElement?.closest('code, pre') == null) {
      texts.push(node as Text);
    }
  }

  for (const node of texts) {
    const matches = [...node.data.matchAll(MARKER)];
    if (matches.length === 0) {
      continue;
    }
    const parts: Node[] = [];
    let end = 0;
    for (const match of matches) {
      parts.push(document.createTextNode(node.data.slice(end, match.index)));
      for (const n of match[1].split(',').map((part) => Number(part.trim()))) {
        const citation = byNumber.get(n);
        parts.push(citation ? chip(document, citation) : document.createTextNode(`[${n}]`));
      }
      end = match.index + match[0].length;
    }
    parts.push(document.createTextNode(node.data.slice(end)));
    node.replaceWith(...parts);
  }
}

function chip(document: Document, citation: SavedCitation): HTMLButtonElement {
  const where = sourceLabel(citation);
  const button = document.createElement('button');
  button.type = 'button';
  button.dataset['cite'] = String(citation.n);
  button.textContent = String(citation.n);
  // Shown on hover before the PDF is opened (06 §5); the label is for screen readers (06 §9).
  button.title = citation.snippet ? `${where}\n${citation.snippet}` : where;
  button.setAttribute('aria-label', `Source ${citation.n}: ${where}`);
  button.className =
    'mx-0.5 inline-flex h-5 min-w-5 -translate-y-0.5 items-center justify-center rounded-full ' +
    'bg-brand-100 px-1.5 text-xs font-medium text-brand-700 hover:bg-brand-500 hover:text-white';
  return button;
}
