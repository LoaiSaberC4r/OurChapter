FROM clamav/clamav:1.5.4
# BR-15 permits 500,000,000-byte videos. Fail closed on incomplete scanning.
RUN printf '\nStreamMaxLength 512M\nMaxFileSize 512M\nMaxScanSize 1024M\nMaxScanTime 480000\nAlertExceedsMax yes\n' >> /etc/clamav/clamd.conf
