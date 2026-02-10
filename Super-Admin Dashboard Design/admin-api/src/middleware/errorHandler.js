import { logger } from '../lib/logger.js';

/**
 * Global error handler middleware
 */
export function errorHandler(err, req, res, next) {
    const requestId = req.requestId || 'unknown';

    logger.error({
        err,
        requestId,
        method: req.method,
        path: req.path,
        adminEmail: req.admin?.email,
    }, 'Request error');

    // Don't leak stack traces in production
    const isDev = process.env.NODE_ENV === 'development';

    res.status(err.status || 500).json({
        success: false,
        error: {
            code: err.code || 'INTERNAL_ERROR',
            message: isDev ? err.message : 'An unexpected error occurred',
        },
        meta: {
            requestId,
            timestamp: new Date().toISOString(),
        },
    });
}
