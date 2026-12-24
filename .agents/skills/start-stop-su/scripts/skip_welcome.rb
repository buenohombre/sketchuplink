module SketchupLinkSkipWelcome
  MAX_ATTEMPTS = 50 # 50 * 0.2s = 10 seconds

  def self.try_open_panel_containers
    return true unless ENV['SKETCHUP_LINK_OPEN_PANEL_CONTAINERS'] == '1'
    return false unless defined?(SketchupLink) && SketchupLink.respond_to?(:show_panel_containers_page)

    SketchupLink.show_panel_containers_page
    true
  rescue StandardError => error
    puts "SketchUp Link failed to open Panel Containers: #{error.class}: #{error.message}"
    true
  end

  def self.open_panel_containers_when_ready
    return if try_open_panel_containers

    attempts = 0
    timer_id = nil
    timer_id = UI.start_timer(0.2, true) do
      attempts += 1
      if try_open_panel_containers || attempts >= MAX_ATTEMPTS
        UI.stop_timer(timer_id) if timer_id
      end
    end
  end

  if ENV['SKETCHUP_LINK_NEW_FROM_TEMPLATE'] == '1'
    UI.start_timer(0.1, false) do
      Sketchup.file_new
      open_panel_containers_when_ready
    end
  else
    open_panel_containers_when_ready
  end
end
