// The little Markdown the release notes use, as plain data and then as elements. Nothing is ever parsed as HTML.
const INLINE = /\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\((https:\/\/[^\s)]+)\)/g;

export function parseInline(text) {
	const parts = [];
	let at = 0;
	for (const match of text.matchAll(INLINE)) {
		if (match.index > at) {
			parts.push({ type: "text", text: text.slice(at, match.index) });
		}
		if (match[1] !== undefined) {
			parts.push({ type: "strong", children: parseInline(match[1]) });
		} else if (match[2] !== undefined) {
			parts.push({ type: "code", text: match[2] });
		} else {
			parts.push({ type: "link", text: match[3], href: match[4] });
		}
		at = match.index + match[0].length;
	}
	if (at < text.length) {
		parts.push({ type: "text", text: text.slice(at) });
	}
	return parts;
}

export function parseBlocks(markdown) {
	const blocks = [];
	let open = null; // the paragraph or item that a next line continues
	for (const raw of markdown.replace(/\r/g, "").split("\n")) {
		const line = raw.trim();
		const heading = /^#{1,6}\s+(.*)$/.exec(line);
		const item = /^[-*]\s+(.*)$/.exec(line);
		if (!line) {
			open = null;
		} else if (heading) {
			blocks.push({ type: "heading", text: heading[1] });
			open = null;
		} else if (item) {
			const last = blocks.at(-1);
			const list = last?.type === "list" ? last : { type: "list", items: [] };
			if (list !== last) {
				blocks.push(list);
			}
			open = { text: item[1] };
			list.items.push(open);
		} else if (open) {
			open.text += ` ${line}`;
		} else {
			open = { type: "paragraph", text: line };
			blocks.push(open);
		}
	}
	return blocks;
}

function inline(parent, text) {
	const add = (to, parts) => {
		for (const part of parts) {
			if (part.type === "text") {
				to.append(part.text);
				continue;
			}
			const element = document.createElement(part.type === "link" ? "a" : part.type);
			if (part.type === "link") {
				element.href = part.href;
			}
			if (part.children) {
				add(element, part.children);
			} else {
				element.textContent = part.text;
			}
			to.append(element);
		}
	};
	add(parent, parseInline(text));
	return parent;
}

export function render(markdown) {
	const out = document.createDocumentFragment();
	for (const block of parseBlocks(markdown)) {
		if (block.type === "list") {
			const list = document.createElement("ul");
			for (const item of block.items) {
				list.append(inline(document.createElement("li"), item.text));
			}
			out.append(list);
		} else {
			out.append(inline(document.createElement(block.type === "heading" ? "h3" : "p"), block.text));
		}
	}
	return out;
}
