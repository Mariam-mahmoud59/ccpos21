import { randomUUID } from 'crypto';

/**
 * Middleware to add request ID to all requests for tracing
 */
export function requestId(req, res, next) {
    req.requestId = req.headers['x-request-id'] || randomUUID();
    res.setHeader('X-Request-Id', req.requestId);
    next();
}
