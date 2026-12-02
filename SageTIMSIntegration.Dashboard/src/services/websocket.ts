import { HubConnectionBuilder, LogLevel, HubConnection } from '@microsoft/signalr';

export class WebSocketService {
  private connection: HubConnection;
  private reconnectAttempts: number = 0;
  private maxReconnectAttempts: number = 5;
  private reconnectInterval: number = 5000;
  private eventHandlers: Map<string, Set<Function>> = new Map();

  constructor(hubUrl: string) {
    this.connection = new HubConnectionBuilder()
      .withUrl(hubUrl)
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: retryContext => {
          if (retryContext.previousRetryCount >= this.maxReconnectAttempts) {
            return null; // Stop retrying
          }

          // Exponential backoff
          return Math.min(1000 * Math.pow(2, retryContext.previousRetryCount), 30000);
        }
      })
      .configureLogging(LogLevel.Warning)
      .build();

    this.setupConnectionEvents();
  }

  private setupConnectionEvents() {
    this.connection.onreconnecting(error => {
      console.warn('Connection lost. Attempting to reconnect...', error);
      this.notifyListeners('connectionStatus', { 
        status: 'reconnecting',
        error 
      });
    });

    this.connection.onreconnected(connectionId => {
      console.info('Connection reestablished.', connectionId);
      this.notifyListeners('connectionStatus', { 
        status: 'connected',
        connectionId 
      });
      this.reconnectAttempts = 0;
    });

    this.connection.onclose(error => {
      console.error('Connection closed.', error);
      this.notifyListeners('connectionStatus', { 
        status: 'disconnected',
        error 
      });

      if (this.reconnectAttempts < this.maxReconnectAttempts) {
        this.reconnectAttempts++;
        setTimeout(() => this.start(), this.reconnectInterval);
      }
    });
  }

  public async start(): Promise<void> {
    try {
      await this.connection.start();
      console.info('Connected to SignalR hub');
      this.notifyListeners('connectionStatus', { status: 'connected' });

      // Register default message handlers
      this.setupMessageHandlers();
    } catch (error) {
      console.error('Error starting connection:', error);
      this.notifyListeners('connectionStatus', { 
        status: 'error',
        error
      });

      // Retry connection
      if (this.reconnectAttempts < this.maxReconnectAttempts) {
        this.reconnectAttempts++;
        setTimeout(() => this.start(), this.reconnectInterval);
      }
    }
  }

  private setupMessageHandlers() {
    // Device status updates
    this.connection.on('ReceiveDeviceStatus', (status) => {
      this.notifyListeners('deviceStatus', status);
    });

    // Transaction updates
    this.connection.on('ReceiveTransactionUpdate', (status) => {
      this.notifyListeners('transactionUpdate', status);
    });

    // Alert notifications
    this.connection.on('ReceiveAlert', (alert) => {
      this.notifyListeners('alert', alert);
    });

    // Queue status updates
    this.connection.on('ReceiveQueueStatus', (status) => {
      this.notifyListeners('queueStatus', status);
    });
  }

  public subscribe(event: string, callback: Function): void {
    if (!this.eventHandlers.has(event)) {
      this.eventHandlers.set(event, new Set());
    }
    this.eventHandlers.get(event)?.add(callback);
  }

  public unsubscribe(event: string, callback: Function): void {
    const handlers = this.eventHandlers.get(event);
    if (handlers) {
      handlers.delete(callback);
    }
  }

  private notifyListeners(event: string, data: any): void {
    const handlers = this.eventHandlers.get(event);
    if (handlers) {
      handlers.forEach(callback => {
        try {
          callback(data);
        } catch (error) {
          console.error(`Error in ${event} handler:`, error);
        }
      });
    }
  }

  public async invokeMethod(method: string, ...args: any[]): Promise<any> {
    try {
      if (this.connection.state !== 'Connected') {
        throw new Error('Connection not established');
      }
      return await this.connection.invoke(method, ...args);
    } catch (error) {
      console.error(`Error invoking method ${method}:`, error);
      throw error;
    }
  }

  public async stop(): Promise<void> {
    try {
      await this.connection.stop();
      this.notifyListeners('connectionStatus', { status: 'disconnected' });
    } catch (error) {
      console.error('Error stopping connection:', error);
      throw error;
    }
  }

  // Device-specific methods
  public async subscribeToDevice(deviceId: string): Promise<void> {
    await this.invokeMethod('SubscribeToDevice', deviceId);
  }

  public async unsubscribeFromDevice(deviceId: string): Promise<void> {
    await this.invokeMethod('UnsubscribeFromDevice', deviceId);
  }

  // Transaction monitoring methods
  public async subscribeToTransaction(transactionId: string): Promise<void> {
    await this.invokeMethod('SubscribeToTransaction', transactionId);
  }

  public async unsubscribeFromTransaction(transactionId: string): Promise<void> {
    await this.invokeMethod('UnsubscribeFromTransaction', transactionId);
  }

  // Alert handling methods
  public async acknowledgeAlert(alertId: string): Promise<void> {
    await this.invokeMethod('AcknowledgeAlert', alertId);
  }

  // Utility method to check connection state
  public isConnected(): boolean {
    return this.connection.state === 'Connected';
  }

  // Method to get connection state details
  public getConnectionState(): ConnectionState {
    return {
      status: this.connection.state,
      reconnectAttempts: this.reconnectAttempts,
      connectionId: this.connection.connectionId
    };
  }
}

// Types for TypeScript support
export interface ConnectionState {
  status: string;
  reconnectAttempts: number;
  connectionId?: string;
}

export interface DeviceStatus {
  deviceId: string;
  isOnline: boolean;
  pendingCount: number;
  metrics: Record<string, string>;
}

export interface TransactionStatus {
  transactionId: string;
  documentId: string;
  status: 'Pending' | 'Processing' | 'Success' | 'Failed';
  timestamp: Date;
  retryCount: number;
}

export interface AlertMessage {
  alertId: string;
  title: string;
  severity: 'Info' | 'Warning' | 'Critical';
  description: string;
  timestamp: Date;
  requiresAcknowledgment: boolean;
}

// Helper function to create WebSocket service instance
export const createWebSocketService = (hubUrl: string): WebSocketService => {
  return new WebSocketService(hubUrl);
};