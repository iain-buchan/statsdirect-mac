import {validate} from '../Content/GraphicalModels/model.mjs';

// A file that is not JSON is named in Windows' words, not with the browser's own parse error.
export const decodeDiagram = text => {
  let parsed;
  try { parsed = JSON.parse(text); } catch { throw new Error('Invalid diagram file.'); }
  return validate(parsed);
};
export const encodeDiagram = model => JSON.stringify(validate(model), null, 2);
