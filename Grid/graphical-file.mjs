import {validate} from '../Content/GraphicalModels/model.mjs';

export const decodeDiagram = text => validate(JSON.parse(text));
export const encodeDiagram = model => JSON.stringify(validate(model), null, 2);
