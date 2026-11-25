// Progress page: the XP counter, the stuck alert and the progress report (filled in a later step).
import { pageHeader } from '../ui.js';

export function build(root) {
  pageHeader(root, 'Progress', 'Count your XP and get warned when something stops working.');
}
