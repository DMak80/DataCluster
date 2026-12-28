FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:11.0
ARG S3WORKER_PUBLISH_DIR=artifacts/e2e/s3worker
COPY ${S3WORKER_PUBLISH_DIR} /opt/s3worker/
RUN chmod +x /opt/s3worker/DataCluster.S3Worker.App
EXPOSE 8080
ENTRYPOINT ["/opt/s3worker/DataCluster.S3Worker.App"]
