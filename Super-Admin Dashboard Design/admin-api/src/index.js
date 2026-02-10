import 'dotenv/config';
import express from 'express';
import cors from 'cors';
import helmet from 'helmet';
import pinoHttp from 'pino-http';
import { rateLimit } from 'express-rate-limit';
import { logger } from './lib/logger.js';
import { supabaseAdmin } from './lib/supabase.js';
import { errorHandler } from './middleware/errorHandler.js';
import { requestId } from './middleware/requestId.js';
import adminRoutes from './routes/admin.js';
import monitoringRoutes from './routes/monitoring.js';
import { startOfflineDetector } from './cron/offlineDetector.js';
import { startRetentionCleanup } from './cron/retentionCleanup.js';

const app = express();
const PORT = process.env.PORT || 3001;

// ============================================
// Security Middleware
// ============================================
app.use(helmet());
app.use(cors({
    origin: process.env.CORS_ORIGINS?.split(',') || ['http://localhost:5173', 'http://localhost:3000'],
    credentials: true,
}));

// ============================================
// Request Logging & Parsing
// ============================================
app.use(requestId);
app.use(pinoHttp({ logger }));
app.use(express.json());

// ============================================
// Rate Limiting
// ============================================
const generalLimiter = rateLimit({
    windowMs: parseInt(process.env.RATE_LIMIT_WINDOW_MS || '60000'),
    max: parseInt(process.env.RATE_LIMIT_MAX_REQUESTS || '100'),
    standardHeaders: true,
    legacyHeaders: false,
    message: { error: { code: 'RATE_LIMIT_EXCEEDED', message: 'Too many requests' } },
});

app.use('/admin', generalLimiter);

// ============================================
// Health Endpoints
// ============================================
app.get('/health', (req, res) => {
    res.json({ status: 'healthy', timestamp: new Date().toISOString() });
});

app.get('/ready', async (req, res) => {
    try {
        const { error } = await supabaseAdmin.from('businesses').select('id').limit(1);
        if (error) throw error;
        res.json({ status: 'ready', supabase: 'connected' });
    } catch (err) {
        logger.error({ err }, 'Supabase connectivity check failed');
        res.status(503).json({ status: 'not_ready', supabase: 'disconnected' });
    }
});

// ============================================
// API Routes
// ============================================
app.use('/admin', adminRoutes);
app.use('/admin', monitoringRoutes);

// ============================================
// Error Handling
// ============================================
app.use(errorHandler);

// 404 handler
app.use((req, res) => {
    res.status(404).json({ error: { code: 'NOT_FOUND', message: 'Endpoint not found' } });
});

// ============================================
// Start Server
// ============================================
app.listen(PORT, () => {
    logger.info({ port: PORT }, 'Super Admin API started');

    // Start cron jobs
    startOfflineDetector();
    startRetentionCleanup();
});

export default app;
